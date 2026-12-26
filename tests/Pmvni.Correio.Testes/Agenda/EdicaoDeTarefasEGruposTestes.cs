using System.Text;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Agenda;

public class EdicaoDeTarefasEGruposTestes
{
    [Theory]
    [InlineData("IN-PROCESS", "PERCENT-COMPLETE:65")]
    [InlineData("COMPLETED", "COMPLETED:20261224T090000Z")]
    [InlineData("CANCELLED", "PERCENT-COMPLETE:40")]
    public async Task EditarTituloDaTarefaPreservaProgressoEEstado(string status, string detalhe)
    {
        using var fluxo = new MemoryStream(Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VTODO\r\nUID:001\r\nSUMMARY:Antes\r\n" +
            $"STATUS:{status}\r\n{detalhe}\r\nEND:VTODO\r\nEND:VCALENDAR\r\n"));
        var tarefa = Assert.Single(await Intercambio.LerIcsAsync(fluxo, "a", "dav", default));
        var depois = Intercambio.Ics(tarefa with { Titulo = "Depois" });
        Assert.Contains("SUMMARY:Depois\r\n", depois);
        Assert.Contains("STATUS:" + status + "\r\n", depois);
        Assert.Contains(detalhe + "\r\n", depois);
    }

    [Theory]
    [InlineData("IN-PROCESS", "PERCENT-COMPLETE:65", "COMPLETED")]
    [InlineData("COMPLETED", "COMPLETED:20261224T090000Z", "NEEDS-ACTION")]
    public async Task MarcarConclusaoEReabrirNaoReaproveitamEstadoAnterior(string status, string detalhe, string esperado)
    {
        using var fluxo = new MemoryStream(Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VTODO\r\nUID:001\r\nSUMMARY:Teste\r\n" +
            $"STATUS:{status}\r\n{detalhe}\r\nEND:VTODO\r\nEND:VCALENDAR\r\n"));
        var tarefa = Assert.Single(await Intercambio.LerIcsAsync(fluxo, "a", "dav", default));
        var depois = Intercambio.Ics(tarefa with { Concluido = !tarefa.Concluido });
        Assert.Contains("STATUS:" + esperado + "\r\n", depois);
        Assert.DoesNotContain("STATUS:" + status + "\r\n", depois);
        Assert.DoesNotContain(detalhe, depois);
    }

    const string Colecao =
        "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:123\r\nFN:Pessoa\r\nEMAIL:antigo@exemplo.invalid\r\nEND:VCARD\r\n" +
        "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:grupo\r\nFN:Equipe\r\nKIND:group\r\nMEMBER:urn:uuid:123\r\n" +
        "MEMBER:mailto:fixo@exemplo.invalid\r\nEND:VCARD\r\n";

    [Fact]
    public void VCardAvulsoExpandeSomenteMembrosDoGrupoSemExporOCatalogo()
    {
        const string terceiro = "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:456\r\nFN:Terceiro\r\nEMAIL:terceiro@exemplo.invalid\r\nEND:VCARD\r\n";
        var pessoas = Intercambio.LerVCard(Colecao + terceiro, "a", "dav", default);
        var grupo = Assert.Single(pessoas, p => p.Grupo);
        var avulso = Intercambio.ExportarVCard(grupo);
        var lido = Assert.Single(Intercambio.LerVCard(avulso, "b", "arquivo/vcf", default));
        Assert.True(lido.Grupo);
        Assert.Equal("antigo@exemplo.invalid, fixo@exemplo.invalid", lido.Enderecos);
        Assert.DoesNotContain("terceiro@exemplo.invalid", avulso);
        Assert.DoesNotContain("urn:uuid:", avulso);
        Assert.Contains("MEMBER:urn:uuid:123", grupo.VCard);
    }

    [Fact]
    public void EnderecoMailtoLiteralNaoPodeSerSubstituidoPorUidDeOutroContato()
    {
        const string terceiro = "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:mailto:fixo@exemplo.invalid\r\n" +
            "FN:Terceiro\r\nEMAIL:terceiro@exemplo.invalid\r\nEND:VCARD\r\n";
        var pessoas = Intercambio.LerVCard(Colecao + terceiro, "a", "dav", default);
        var grupo = Assert.Single(pessoas, p => p.Grupo);
        Assert.Equal("antigo@exemplo.invalid, fixo@exemplo.invalid", grupo.Enderecos);
        Assert.DoesNotContain("terceiro@exemplo.invalid", Intercambio.ExportarVCard(grupo));
        Assert.Equal(terceiro, Intercambio.ExportarVCard(pessoas[2]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NaoMisturaCatalogosNemAlteraGrupoFixoAoAtualizarGrupo(bool remoto)
    {
        PessoaCorreio[] Ler(string origem, string email) =>
            Intercambio.LerVCard(Colecao.Replace("antigo@", email + "@"), "a", origem, default)
                .Select((p,i) => remoto ? p with { Remoto = new(origem, $"{i}.vcf", "\"tag\"", p.Grupo) } : p).ToArray();
        var pessoas = Ler("um", "primeiro");
        var outros = Ler("dois", "segundo");
        var grupoFixo = new PessoaCorreio("a", "Sem vínculos", pessoas[0].Enderecos) { Grupo = true };
        var antes = new Preferencias { Pessoas = [.. pessoas, .. outros, grupoFixo] };
        var depois = CatalogoAgenda.Alterar(antes, "a", pessoas[0], null);
        Assert.Equal("fixo@exemplo.invalid", depois.Pessoas[0].Enderecos);
        Assert.Equal(outros[1], depois.Pessoas[2]);
        Assert.Equal(grupoFixo, depois.Pessoas[3]);
        Assert.Equal("primeiro@exemplo.invalid, fixo@exemplo.invalid", antes.Pessoas[1].Enderecos);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void GrupoRespeitaAlteracaoOuRemocaoDoContatoVinculadoPorUid(bool remoto, bool excluir)
    {
        PessoaCorreio[] Ler(string conta) => Intercambio.LerVCard(Colecao, conta, remoto ? "dav" : "arquivo/vcf", default)
            .Select((p,i) => remoto ? p with { Remoto = new("dav", $"{i}.vcf", "\"tag\"", p.Grupo) } : p).ToArray();
        var pessoas = Ler("a");
        var outraConta = Ler("b");
        var antes = new Preferencias { Pessoas = [.. pessoas, .. outraConta] };
        var anterior = pessoas[0];
        var novo = anterior with { Enderecos = "novo@exemplo.invalid" };
        novo = novo with { VCard = Intercambio.VCard(novo, anterior) };
        var depois = CatalogoAgenda.Alterar(antes, "a", anterior, excluir ? null : novo);
        var grupo = Assert.Single(depois.Pessoas, p => p.Grupo && p.ContaId == "a");
        Assert.Equal(pessoas[1].VCard, grupo.VCard);
        Assert.Equal(pessoas[1].Remoto, grupo.Remoto);
        Assert.Equal(outraConta, depois.Pessoas.Where(p => p.ContaId == "b"));
        Assert.Contains("fixo@exemplo.invalid", grupo.Enderecos);
        Assert.DoesNotContain("antigo@exemplo.invalid", grupo.Enderecos);
        Assert.Equal(!excluir, grupo.Enderecos.Contains("novo@exemplo.invalid"));
        var exportado = Intercambio.ExportarVCard(grupo);
        Assert.DoesNotContain("antigo@exemplo.invalid", exportado);
        Assert.Equal(grupo.Enderecos, Assert.Single(Intercambio.LerVCard(exportado, "b", "arquivo/vcf", default)).Enderecos);
    }
}
