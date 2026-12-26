using System.Text.Json;

namespace Pmvni.Correio.Testes;

public sealed class EtiquetasCodificadasTestes
{
    const string ChaveLegada = "processos=20n=c3=9acleo=20azul";

    static Resumo Mensagem(string chave = ChaveLegada, string conta = "a") =>
        new(new(conta, "INBOX", 71, 22), "Exemplo", "teste@laboratorio.invalid", DateTimeOffset.UnixEpoch)
        { Etiquetas = [chave], MessageId = "msg@laboratorio.invalid" };

    static Etiqueta Cartao(Preferencias opcoes, Resumo mensagem) =>
        Assert.Single(Assert.Single(Assert.Single(Conversas.Agrupar([mensagem], opcoes.Etiquetas,
            referencias: opcoes.ReferenciasEtiquetas)).Cartoes).Marcas).Etiqueta;

    [Theory]
    [InlineData(ChaveLegada, "PROCESSOS NÚCLEO AZUL", TipoEtiqueta.Responsavel)]
    [InlineData("processos=20n=c3=bacleo=20azul", "processos núcleo azul", TipoEtiqueta.Responsavel)]
    [InlineData("Processos=20=C3=81rea=20TI", "Processos Área TI", TipoEtiqueta.Responsavel)]
    [InlineData("Categoria=20n=C3=9Acleo", "Categoria nÚcleo", TipoEtiqueta.Categoria)]
    [InlineData("PROCESSOS=20N=C3=9ACLEO=20AZUL", "PROCESSOS NÚCLEO AZUL", TipoEtiqueta.Responsavel)]
    [InlineData("Aprova=C3=A7=C3=A3o=20t=C3=A9cnica", "Aprovação técnica", TipoEtiqueta.Categoria)]
    [InlineData("Equipe=20Norte", "Equipe Norte", TipoEtiqueta.Categoria)]
    public void ExibeUtf8SemTrocarIdentificadores(string chave, string nome, TipoEtiqueta tipo)
    {
        var mensagem = Mensagem(chave);
        var opcoes = new Preferencias();
        var exibida = Cartao(opcoes, mensagem);
        Assert.Equal(nome, exibida.Nome);
        Assert.Equal(chave, exibida.Chave);
        Assert.Equal(tipo, exibida.Tipo);
        Assert.Equal(exibida, Assert.Single(opcoes.Catalogo("a", [mensagem])));
        Assert.Equal(chave, Assert.Single(mensagem.Etiquetas));
        Assert.Equal(new Chave("a", "INBOX", 71, 22), mensagem.Chave);
        Assert.Empty(opcoes.Etiquetas);
    }

    [Theory]
    [InlineData("urgente")]
    [InlineData("$label1")]
    [InlineData("Área Sul")]
    [InlineData("nome%20comum")]
    [InlineData("ano=2026")]
    [InlineData("prioridade=42")]
    [InlineData("equipe=20azul=XY")]
    [InlineData("equipe=20azul=")]
    [InlineData("equipe=20azul=A")]
    [InlineData("equipe=C3")]
    [InlineData("equipe=FF=FE")]
    [InlineData("equipe=20azul=0A")]
    [InlineData("equipe=20azul=C2=85")]
    [InlineData("equipe=20azul=E2=80=AE")]
    [InlineData("equipe=20azul=EF=BF=BD")]
    public void ChaveLiteralOuAmbiguaPermaneceIntacta(string chave)
    {
        Assert.Equal(chave, Cartao(new(), Mensagem(chave)).Nome);
    }

    [Fact]
    public void CatalogoHerdadoGanhaDaSugestaoERespeitaContaECor()
    {
        var origem = new Etiqueta("a", "codigo", "Processos Núcleo Azul", "#A1B2C3", TipoEtiqueta.Responsavel, 9)
            { ImportadaImap = true };
        var opcoes = new Preferencias
        {
            Etiquetas = [origem, origem with { ContaId = "b", Cor = "#FF00FF" }],
            ReferenciasEtiquetas = [new("a", "Núcleo Azul", "#000000"), new("c", "Núcleo Azul", "#FFEE11")]
        };
        var exibida = Cartao(opcoes, Mensagem());
        Assert.Equal(origem.Nome, exibida.Nome);
        Assert.Equal(origem.Cor, exibida.Cor);
        Assert.Equal(origem.Ordem, exibida.Ordem);
        Assert.Equal(ChaveLegada, exibida.Chave);
        var avulsa = Cartao(opcoes, Mensagem(conta: "c"));
        Assert.Equal("processos Núcleo Azul", avulsa.Nome);
        Assert.Equal("#FFEE11", avulsa.Cor);
        Assert.Equal("#537E9C", Cartao(opcoes, Mensagem(conta: "d")).Cor);
    }

    [Fact]
    public void PreservaNomePersonalizadoEProjetaSomenteNomeBrutoNaImportacao()
    {
        var personalizada = new Etiqueta("a", ChaveLegada, "Texto=20escolhido", "#123456", TipoEtiqueta.Categoria, 1);
        var antiga = personalizada with { ContaId = "b", Nome = ChaveLegada, ImportadaImap = true };
        var opcoes = new Preferencias { Etiquetas = [personalizada, antiga] };
        var original = JsonSerializer.Serialize(opcoes);
        Assert.Equal(personalizada, Cartao(opcoes, Mensagem()));
        var mensagem = Mensagem(conta: "b");
        var exibida = Assert.Single(opcoes.Catalogo("b", [mensagem]));
        Assert.Equal("PROCESSOS NÚCLEO AZUL", exibida.Nome);
        Assert.Equal(antiga.Cor, exibida.Cor);
        Assert.Equal(antiga.Chave, exibida.Chave);
        Assert.Equal(exibida, Cartao(opcoes, mensagem));
        Assert.Equal(original, JsonSerializer.Serialize(opcoes));
    }

    [Fact]
    public void GmailPreservaMarcadorLiteralMesmoEmFormatoDeKeyword()
    {
        var opcoes = new Preferencias().ComMarcadores("a", [new(ChaveLegada) { Gmail = true }]);
        var mensagem = Mensagem() with { GmailMessageId = 123 };
        Assert.Equal(ChaveLegada, Assert.Single(opcoes.Etiquetas).Nome);
        Assert.Equal(ChaveLegada, Assert.Single(opcoes.Catalogo("a", [mensagem])).Nome);
        Assert.Equal(ChaveLegada, Cartao(opcoes, mensagem).Nome);
        Assert.Equal(ChaveLegada, Cartao(new(), mensagem).Nome);
        Assert.Equal(ChaveLegada, Assert.Single(new Preferencias().Catalogo("a", [mensagem])).Nome);
    }
}
