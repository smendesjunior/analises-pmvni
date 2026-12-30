using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class DestinoArquivoImapTestes
{
    static readonly DateOnly Data = new(2026, 12, 30);
    const string Etapa = "DESPACHO 03 - 2026-12-29 - Análise final";

    static string[] Subpastas(DestinoArquivoImap destino)
    {
        Assert.All(destino.Estrutura, pasta => Assert.Equal(destino.Pasta.Take(3), pasta.Take(3)));
        Assert.Contains(destino.Estrutura, pasta => pasta.SequenceEqual(destino.Pasta));
        var nomes = destino.Estrutura.Select(pasta => string.Join('/', pasta.Skip(3))).ToArray();
        Assert.Equal(nomes.Length, nomes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("DOCUMENTOS", nomes);
        Assert.Contains("PROJETO", nomes);
        Assert.Contains("PROJETO/INICIAL", nomes);
        Assert.Contains("PROJETO/PROJETO APROVADO", nomes);
        Assert.Contains("DESPACHOS", nomes);
        return nomes;
    }

    [Fact]
    public void PranchaPreservaNomeOriginalAnoESubpastasSomenteDoProcessoDeOrigem()
    {
        using var raiz = Ambiente.PastaDeTeste("imap-prancha");
        const string nome = "FINALIZADO - 0007-2025 - JOÃO E CIA. LTDA";
        var processo = Path.Combine(raiz, "2025", nome);
        var revisao = Directory.CreateDirectory(Path.Combine(processo, "PROJETO", "REVISÃO 02", "FOLHAS", "A")).FullName;
        Directory.CreateDirectory(Path.Combine(processo, "DOCUMENTOS", "Licenças"));
        Directory.CreateDirectory(Path.Combine(processo, "RELATÓRIO 01 - 2025-12-20"));
        Directory.CreateDirectory(Path.Combine(processo, Etapa, "Anexos"));
        Directory.CreateDirectory(Path.Combine(processo, ".pmvni-ai", "Controle"));
        Directory.CreateDirectory(Path.Combine(raiz, "2025", "7 - 2025 - OUTRA PASTA", "Sigiloso"));
        Directory.CreateDirectory(Path.Combine(raiz, "2026", "7 - 2026 - HOMÔNIMO", "Particular"));

        var destino = DestinoArquivoImap.Projeto(raiz, Path.Combine(revisao, "Prancha.pdf"), "7/2025", null, Data);

        Assert.Equal(new[] { "PROCESSOS", "2025", nome, "PROJETO", "PROJETO APROVADO" }, destino.Pasta);
        var pastas = Subpastas(destino);
        Assert.Contains("PROJETO/REVISÃO 02/FOLHAS/A", pastas);
        Assert.Contains("DOCUMENTOS/Licenças", pastas);
        Assert.Contains("RELATÓRIO 01 - 2025-12-20", pastas);
        Assert.Contains("DESPACHOS/" + Etapa + "/Anexos", pastas);
        Assert.DoesNotContain(Etapa, pastas);
        Assert.DoesNotContain(pastas, pasta => pasta.StartsWith('.') || pasta is "Sigiloso" or "Particular");
        Assert.False(Directory.Exists(Path.Combine(processo, "PROJETO", "PROJETO APROVADO")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DespachoMantemAEtapaGravadaMesmoQuandoAOrigemVemSoDaEntrega(bool indicarProcesso)
    {
        using var raiz = Ambiente.PastaDeTeste("imap-despacho");
        const string nome = "PROC. 0023B - 2024 - REQUERENTE";
        var processo = Path.Combine(raiz, "2024", nome);
        var entrega = Directory.CreateDirectory(Path.Combine(processo, Etapa)).FullName;
        Directory.CreateDirectory(Path.Combine(processo, "DESPACHOS", "DESPACHO 02 - 2025-01-10"));
        Directory.CreateDirectory(Path.Combine(processo, "DOCUMENTOS", "Outros"));

        var destino = DestinoArquivoImap.Despacho(raiz, indicarProcesso ? processo : null, entrega,
            indicarProcesso ? "0023B/2024" : null, null, Data);

        Assert.Equal(new[] { "PROCESSOS", "2024", nome, "DESPACHOS", Etapa }, destino.Pasta);
        var pastas = Subpastas(destino);
        Assert.Contains("DOCUMENTOS/Outros", pastas);
        Assert.Contains("DESPACHOS/DESPACHO 02 - 2025-01-10", pastas);
        Assert.DoesNotContain(Etapa, pastas);
    }

    [Fact]
    public void PranchaExternaSoUsaProtocoloCompletoEUnicoDoAnoSolicitado()
    {
        using var raiz = Ambiente.PastaDeTeste("imap-externa");
        const string nome = "FINALIZADO - 0007-2024 - ANTIGO";
        Directory.CreateDirectory(Path.Combine(raiz, "2024", nome, "Vistoria"));
        Directory.CreateDirectory(Path.Combine(raiz, "2024", "77 - 2024 - OUTRO", "Outros"));
        var homonimo = Directory.CreateDirectory(Path.Combine(raiz, "2026", "7 - 2026 - ATUAL", "Particular")).FullName;
        var destino = DestinoArquivoImap.Projeto(raiz, Path.Combine(homonimo, "Prancha.pdf"), "7 / 2024", null, Data);
        Assert.Equal(new[] { "PROCESSOS", "2024", nome, "PROJETO", "PROJETO APROVADO" }, destino.Pasta);
        Assert.Contains("Vistoria", Subpastas(destino));

        Directory.CreateDirectory(Path.Combine(raiz, "2024", "7 - 2024 - DUPLICADO", "Reservado"));
        var ambiguo = DestinoArquivoImap.Projeto(raiz, null, "7/2024", null, Data);
        Assert.Equal("7 - 2024 - REQUERENTE NÃO INFORMADO", ambiguo.Pasta[2]);
        Assert.Equal(5, Subpastas(ambiguo).Length);
        var semAno = DestinoArquivoImap.Projeto(raiz, null, "7", null, Data);
        Assert.Equal(5, Subpastas(semAno).Length);
    }

    [Fact]
    public void IdentificadorEspecialReutilizaOCodigoDoDiretorioSemPrecisarDoMarcador()
    {
        using var raiz = Ambiente.PastaDeTeste("imap-id");
        var nome = CriacaoProcesso.ComponenteDaPasta("A B") + " - 2024 - FICTÍCIO";
        Directory.CreateDirectory(Path.Combine(raiz, "2024", nome, "Licença"));
        var destino = DestinoArquivoImap.Projeto(raiz, null, "A B/2024", null, Data);
        Assert.Equal(nome, destino.Pasta[2]);
        Assert.Contains("Licença", Subpastas(destino));
    }

    [Fact]
    public void AvulsoNaoPublicaPastasPessoaisNemPastasDeOutroProcesso()
    {
        using var ambiente = Ambiente.PastaDeTeste("imap-avulso");
        var raiz = Directory.CreateDirectory(Path.Combine(ambiente, "PROCESSOS")).FullName;
        var pessoal = Directory.CreateDirectory(Path.Combine(ambiente, "PROCESSOS antigos", "2026", "9 - 2026 - TERCEIRO")).FullName;
        Directory.CreateDirectory(Path.Combine(pessoal, "Particular"));
        var destino = DestinoArquivoImap.Despacho(raiz, null, pessoal, null, null, Data);
        Assert.Equal(new[] { "PROCESSOS", "2026", "SEM PROCESSO - 2026 - REQUERENTE NÃO INFORMADO",
            "DESPACHOS", "DESPACHO 01 - 2026-12-30" }, destino.Pasta);
        Assert.Equal(6, Subpastas(destino).Length);

        var fora = DestinoArquivoImap.Despacho(raiz, pessoal, Path.Combine(pessoal, Etapa), null, "Ána / Souza", Data);
        Assert.Equal("SEM PROCESSO - 2026 - ANA SOUZA", fora.Pasta[2]);
        Assert.Equal(6, Subpastas(fora).Length);
    }

    [Fact]
    public void SemRaizUsaOSDadosSegurosSemCriarNiveisComBarras()
    {
        var destino = DestinoArquivoImap.Projeto(null, null, "420B/2023", "Vitória / Souza\\Lima\u202e", Data);
        Assert.Equal(new[] { "PROCESSOS", "2023", "420B - 2023 - VITORIA SOUZA LIMA", "PROJETO", "PROJETO APROVADO" }, destino.Pasta);
        Assert.Equal(5, Subpastas(destino).Length);
    }

    [Fact]
    public void AtalhosParaForaDaRaizNaoSaoEspelhados()
    {
        using var ambiente = Ambiente.PastaDeTeste("imap-link");
        var raiz = Path.Combine(ambiente, "PROCESSOS");
        var processo = Directory.CreateDirectory(Path.Combine(raiz, "2025", "1 - 2025 - EXEMPLO")).FullName;
        var fora = Directory.CreateDirectory(Path.Combine(ambiente, "Pessoal")).FullName;
        Directory.CreateDirectory(Path.Combine(fora, "Privado"));
        try { Directory.CreateSymbolicLink(Path.Combine(processo, "Atalho"), fora); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        var destino = DestinoArquivoImap.Projeto(raiz, Path.Combine(processo, "Original.pdf"), null, null, Data);
        Assert.Equal(5, Subpastas(destino).Length);
    }
}
