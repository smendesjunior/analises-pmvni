using System.Text;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Agenda;

public class CatalogoAgendaTestes
{
    static MemoryStream Dados(string texto) => new(Encoding.UTF8.GetBytes(texto));

    [Theory]
    [InlineData(",")]
    [InlineData(";")]
    [InlineData("\t")]
    public async Task CsvPortuguesAceitaColunasEntreAspasEIgnoraRepeticao(string separador)
    {
        using var arquivo = Dados($"Nome{separador}Sobrenome{separador}E-mail{separador}Empresa{separador}Celular\r\n" +
            $"Contato{separador}Sintético{separador}a@equipe.invalid{separador}\"Exemplo{separador} Teste\"{separador}111\r\n");
        var lote = await LoteAgenda.LerAsync("a", "dados.CSV", arquivo, default);
        var pessoa = Assert.Single(lote.Pessoas);
        Assert.Equal("Contato Sintético", pessoa.Nome);
        Assert.Equal("111", pessoa.Telefone);
        Assert.Equal($"Exemplo{separador} Teste", pessoa.Empresa);
        var resultado = lote.Adicionar(new());
        Assert.Equal(1, lote.Preparar(resultado).Ignorados);
        Assert.Empty(lote.Preparar(resultado).Pessoas);
        Assert.Throws<InvalidOperationException>(() => lote.Adicionar(resultado));
        Assert.Single(lote.Preparar(new() { Pessoas = [pessoa with { ContaId = "b" }] }).Pessoas);
    }

    [Fact]
    public async Task CsvLegadoWindows1252PreservaAcentosEMembrosDoGrupo()
    {
        var codificacao = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        using var dados = new MemoryStream(codificacao.GetBytes("sep=;\r\nDisplay Name;Primary Email;Secondary Email;Grupo\r\n" +
            "Revisão;a@equipes.invalid;b@equipes.invalid;Sim"));
        var pessoa = Assert.Single((await LoteAgenda.LerAsync("teste", "grupo.csv", dados, default)).Pessoas);
        Assert.True(pessoa.Grupo);
        Assert.Equal("Revisão", pessoa.Nome);
        Assert.Equal("a@equipes.invalid, b@equipes.invalid", pessoa.Enderecos);
        using var vcard = Dados(Intercambio.VCard(pessoa));
        var grupo = Assert.Single((await LoteAgenda.LerAsync("teste", "grupo.vcf", vcard, default)).Pessoas);
        Assert.True(grupo.Grupo);
        Assert.Equal(pessoa.Enderecos, grupo.Enderecos);
    }

    [Theory]
    [InlineData("Coluna,Outra\nA,B")]
    [InlineData("Nome,Email\nA,quebrado")]
    [InlineData("Nome,Email\nA,um@equipe.invalid,valor-extra")]
    [InlineData("Nome,Email\nA,\"sem-fechar")]
    public async Task CsvInvalidoInterrompeAntesDaGravacao(string texto)
    {
        using var arquivo = Dados(texto);
        await Assert.ThrowsAsync<InvalidDataException>(() => LoteAgenda.LerAsync("teste", "dados.csv", arquivo, default));
    }

    [Fact]
    public async Task ConviteNaoSobrescreveVersaoLocalNemExecutaAlarme()
    {
        const string conteudo = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:abc\r\n" +
            "SUMMARY:Vistoria\r\nDTSTART;VALUE=DATE:20261120\r\nDTEND;VALUE=DATE:20261123\r\n" +
            "ATTENDEE:mailto:convidado@teste.invalid\r\nBEGIN:VALARM\r\nACTION:DISPLAY\r\nEND:VALARM\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        using var a = Dados(conteudo);
        var lote = await LoteAgenda.LerAsync("equipe", "convite.ics", a, default);
        var original = Assert.Single(lote.Agenda);
        var dia = new DateTime(2026, 11, 20);
        Assert.True(CatalogoAgenda.Ocorre(original, dia));
        Assert.True(CatalogoAgenda.Ocorre(original, dia.AddDays(2)));
        Assert.False(CatalogoAgenda.Ocorre(original, dia.AddDays(3)));
        Assert.True(ClienteAgendaDav.RequerPreservacao(original.Ics));
        Assert.Contains("ATTENDEE", original.Ics);
        Assert.Contains("VALARM", original.Ics);
        var locais = lote.Adicionar(new());
        using var b = Dados(conteudo.Replace("20261120", "20261121"));
        var alterada = await LoteAgenda.LerAsync("equipe", "novo.ics", b, default);
        Assert.Equal(1, alterada.Preparar(locais).Ignorados);
        Assert.Equal(dia, locais.Agenda[0].Inicio.Date);
    }

    [Fact]
    public async Task TarefaSemInicioSoComPrazoPodeSerConcluidaEReaberta()
    {
        using var arquivo = Dados("BEGIN:VCALENDAR\r\nBEGIN:VTODO\r\nUID:t\r\nSUMMARY:Analisar\r\nDUE;VALUE=DATE:20261003\r\nEND:VTODO\r\nEND:VCALENDAR");
        var a = Assert.Single((await LoteAgenda.LerAsync("equipe", "teste.ics", arquivo, default)).Agenda);
        Assert.True(a.Tarefa);
        Assert.True(CatalogoAgenda.Ocorre(a, new(2026, 10, 3)));
        var concluido = CatalogoAgenda.Validar(a with { Concluido = true });
        using var saida = Dados(Intercambio.Ics(concluido));
        Assert.True(Assert.Single((await LoteAgenda.LerAsync("equipe", "saida.ics", saida, default)).Agenda).Concluido);
    }

    [Fact]
    public void AlteracaoEExclusaoConferemContaERevisao()
    {
        var a = new PessoaCorreio("a", "Equipe", "a@exemplo.invalid");
        var outro = a with { ContaId = "b" };
        var p = new Preferencias { Pessoas = [a, outro] };
        Assert.Throws<InvalidOperationException>(() => CatalogoAgenda.Alterar(p, "b", a, null));
        Assert.Throws<InvalidOperationException>(() => CatalogoAgenda.Alterar(p, "a", a, outro));
        var novo = a with { Nome = "Equipe de análise" };
        var revisao = CatalogoAgenda.Alterar(p, "a", a, novo);
        Assert.Throws<InvalidOperationException>(() => CatalogoAgenda.Alterar(revisao, "a", a, null));
        Assert.Equal(outro, Assert.Single(CatalogoAgenda.Alterar(revisao, "a", novo, null).Pessoas));
    }
}
