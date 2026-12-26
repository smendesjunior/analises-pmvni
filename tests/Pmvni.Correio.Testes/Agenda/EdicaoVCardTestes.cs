using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Agenda;

public sealed class EdicaoVCardTestes
{
    const string Contato = "BEGIN:VCARD\r\nVERSION:3.0\r\nUID:um\r\nFN:Nome original\r\n" +
        "item1.EMAIL;TYPE=work;PREF=1:contato@laboratorio.invalid\r\nitem1.X-ABLabel:Trabalho\r\n" +
        "TEL;TYPE=CELL:0000\r\nTEL;TYPE=HOME:1111\r\nORG:Organização;Unidade\r\nEND:VCARD\r\n";

    [Fact]
    public void MudarNomeMantemTipoPreferenciaNumerosAdicionaisECamposEstruturados()
    {
        var contato = Intercambio.LerVCard(Contato, "a", "teste", default).Single();
        var salvo = Intercambio.VCard(contato with { Nome = "Nome corrigido" }, contato);
        Assert.Equal(Contato.Replace("Nome original", "Nome corrigido"), salvo);
        var telefone = Intercambio.VCard(contato with { Telefone = "2222" }, contato);
        Assert.Equal(Contato.Replace("0000", "2222"), telefone);
    }

    [Fact]
    public void MudarEnderecosConservaOsParametrosDosQueFicaram()
    {
        var contato = Intercambio.LerVCard(Contato, "a", "teste", default).Single();
        var salvo = Intercambio.VCard(contato with { Enderecos = contato.Enderecos + ", outro@laboratorio.invalid" }, contato);
        Assert.Contains("item1.EMAIL;TYPE=work;PREF=1:contato@laboratorio.invalid", salvo);
        Assert.Contains("EMAIL:outro@laboratorio.invalid", salvo);
        var relido = Assert.Single(Intercambio.LerVCard(salvo, "a", "teste", default));
        Assert.Equal("contato@laboratorio.invalid, outro@laboratorio.invalid", relido.Enderecos);
    }

    [Fact]
    public void EditarNomeDoGrupoMantemReferenciaPorUidSemConverterEmEnderecoFixo()
    {
        const string grupo = "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:equipe\r\nFN:Uma equipe\r\nKIND:group\r\nMEMBER:urn:uuid:um\r\nEND:VCARD\r\n";
        var pessoas = Intercambio.LerVCard(Contato + grupo, "a", "teste", default);
        var salvo = Intercambio.VCard(pessoas[1] with { Nome = "Equipe atualizada" }, pessoas[1]);
        Assert.Contains("MEMBER:urn:uuid:um", salvo);
        Assert.DoesNotContain("contato@", salvo);
        Assert.Equal(pessoas[1].Enderecos, Intercambio.LerVCard(Contato + salvo, "a", "teste", default)[1].Enderecos);
    }
}
