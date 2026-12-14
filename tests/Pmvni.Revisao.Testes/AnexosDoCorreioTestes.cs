using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Ligação do e-mail com o processo (2026-12-04): achar a pasta pelo número/ano do assunto, subpastas, nomes que nunca
/// sobrescrevem, cópia e desfazer.</summary>
public sealed class AnexosDoCorreioTestes : IDisposable
{
    readonly string raiz = Path.Combine(Path.GetTempPath(), "pmvni-anexos-correio-" + Guid.NewGuid().ToString("N"));

    public AnexosDoCorreioTestes() => Directory.CreateDirectory(raiz);

    public void Dispose()
    {
        try { Directory.Delete(raiz, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    string Pasta(params string[] partes)
    {
        var p = Path.Combine([raiz, .. partes]);
        Directory.CreateDirectory(p);
        return p;
    }

    string Arquivo(string pasta, string nome, string conteudo = "x")
    {
        var c = Path.Combine(pasta, nome);
        File.WriteAllText(c, conteudo);
        return c;
    }

    [Theory]
    [InlineData("Processo 123/2026 - análise", 123, 2026)]
    [InlineData("RE: ENC: proc. 0045 / 2025", 45, 2025)]
    [InlineData("Protocolo 999999/2099", 999999, 2099)]
    [InlineData("Vistoria 14/12/2026 do processo 321/2026", 321, 2026)]
    [InlineData("Processo 12/2026 em 07 / 02 / 2026", 12, 2026)]
    [InlineData("Re: 00321/2026 - retorno do processo 321 / 2026", 321, 2026)]
    public void numero_e_ano_do_assunto(string assunto, int numero, int ano) =>
        Assert.Equal((numero, ano), AnexosDoCorreio.DoAssunto(assunto));

    [Theory]
    [InlineData("Reunião de segunda")]
    [InlineData("Data 12/1999")]
    [InlineData("Reunião em 14/12/2026")]
    [InlineData("Vistoria 7 / 2 / 2026")]
    [InlineData("Processos 222/2026 e 333/2026")]
    [InlineData("Processos 222/2025 / 222/2026")]
    [InlineData("1234567/2026")]
    [InlineData(null)]
    public void assunto_sem_processo_unico(string? assunto) => Assert.Null(AnexosDoCorreio.DoAssunto(assunto));

    [Fact]
    public void localiza_por_numero_e_ano_com_zeros_finalizado_e_varias()
    {
        Pasta("2026", "0123 - 2026 - FULANO");
        Pasta("2026", "1234 - 2026 - OUTRO");
        Pasta("2025", "FINALIZADO - 77 - 2025 - BELTRANO");
        Pasta("2025", "500 - 2025 - A");
        Pasta("2025", "500-2025 - B");
        var todos = Processos.Listar(raiz, CancellationToken.None).Itens;

        Assert.Equal("0123 - 2026 - FULANO", Assert.Single(AnexosDoCorreio.Localizar(todos, 123, 2026)).NomePasta);
        Assert.Single(AnexosDoCorreio.Localizar(todos, 77, 2025));
        Assert.Equal(2, AnexosDoCorreio.Localizar(todos, 500, 2025).Count);
        Assert.Empty(AnexosDoCorreio.Localizar(todos, 12, 2026));      // "12" não acha o 123 nem o 1234
        Assert.Empty(AnexosDoCorreio.Localizar(todos, 123, 2025));
    }

    [Fact]
    public void subpastas_ate_dois_niveis_sem_ocultas_nem_de_ponto()
    {
        var p = Pasta("2026", "1 - 2026 - X");
        Pasta("2026", "1 - 2026 - X", "DOCUMENTOS");
        Pasta("2026", "1 - 2026 - X", "PROJETO", "INICIAL", "FUNDO");
        Pasta("2026", "1 - 2026 - X", "DESPACHO 01 - 2026-12-01");
        Pasta("2026", "1 - 2026 - X", ".pmvni-ai", "rev");
        var oculta = Pasta("2026", "1 - 2026 - X", "OCULTA");
        File.SetAttributes(oculta, File.GetAttributes(oculta) | FileAttributes.Hidden);

        var s = AnexosDoCorreio.Subpastas(p);

        Assert.Equal(["DESPACHO 01 - 2026-12-01", "DOCUMENTOS", "PROJETO", Path.Combine("PROJETO", "INICIAL")], s);
    }

    [Fact]
    public void preferida_e_a_ultima_escolhida_ou_documentos()
    {
        IReadOnlyList<string> s = ["DOCUMENTOS", "PROJETO", Path.Combine("PROJETO", "INICIAL")];
        Assert.Equal(2, AnexosDoCorreio.Preferida(s, @"projeto\inicial\"));
        Assert.Equal(0, AnexosDoCorreio.Preferida(s, "NÃO EXISTE"));
        Assert.Equal(0, AnexosDoCorreio.Preferida(s, null));
        Assert.Equal(-1, AnexosDoCorreio.Preferida(["PROJETO"], null));
    }

    [Theory]
    [InlineData("OFÍCIOS", true)]
    [InlineData(@"PROJETO\REVISÃO 03", true)]
    [InlineData("", false)]
    [InlineData("..", false)]
    [InlineData(@"..\FORA", false)]
    [InlineData(@"C:\Windows", false)]
    [InlineData("A:B", false)]
    [InlineData("NOME?", false)]
    [InlineData("CON", false)]
    [InlineData("PASTA.", false)]
    [InlineData(@"A\\B", false)]
    [InlineData(".oculta", false)]
    public void valida_nome_de_subpasta_nova(string nome, bool valido) =>
        Assert.Equal(valido, AnexosDoCorreio.MotivoSubpastaInvalida(nome) is null);

    [Fact]
    public void caminho_da_subpasta_nunca_sai_do_processo()
    {
        var p = Pasta("P");
        Assert.Equal(Path.Combine(p, "PROJETO", "INICIAL"), AnexosDoCorreio.CaminhoDaSubpasta(p, "PROJETO/INICIAL"));
        Assert.Throws<ArgumentException>(() => AnexosDoCorreio.CaminhoDaSubpasta(p, @"..\FORA"));
        Assert.True(AnexosDoCorreio.Dentro(p, Path.Combine(p, "a", "b.pdf")));
        Assert.False(AnexosDoCorreio.Dentro(p, Path.Combine(p, "..", "P2", "b.pdf")));
        Assert.False(AnexosDoCorreio.Dentro(p, p));
    }

    [Theory]
    [InlineData("planta.pdf", "planta.pdf")]
    [InlineData("a/b:c?.pdf", "a_b_c_.pdf")]
    [InlineData("  nome final. ", "nome final")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("", "anexo")]
    [InlineData("???", "anexo")]
    public void nome_de_arquivo_seguro(string nome, string esperado) => Assert.Equal(esperado, AnexosDoCorreio.NomeDeArquivo(nome));

    [Fact]
    public void nome_longo_fica_com_a_extensao()
    {
        var n = AnexosDoCorreio.NomeDeArquivo(new string('a', 400) + ".pdf");
        Assert.True(n.Length <= 150);
        Assert.EndsWith(".pdf", n);
    }

    [Fact]
    public void caminho_livre_nunca_sobrescreve()
    {
        var p = Pasta("D");
        Assert.Equal(Path.Combine(p, "planta.pdf"), AnexosDoCorreio.CaminhoLivre(p, "planta.pdf"));
        Arquivo(p, "planta.pdf");
        Arquivo(p, "planta (2).pdf");
        Assert.Equal(Path.Combine(p, "planta (3).pdf"), AnexosDoCorreio.CaminhoLivre(p, "planta.pdf"));
        var prometidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(p, "planta (3).pdf") };
        Assert.Equal(Path.Combine(p, "PLANTA (4).pdf"), AnexosDoCorreio.CaminhoLivre(p, "PLANTA.pdf", prometidos));
    }

    [Fact]
    public void copia_com_nomes_repetidos_e_desfaz_so_o_que_nao_mudou()
    {
        var origem = Pasta("tmp");
        var a = Arquivo(origem, "1", "um");
        var b = Arquivo(origem, "2", "dois");
        var c = Arquivo(origem, "3", "tres");
        var destino = Path.Combine(raiz, "PROC", "DOCUMENTOS");
        Directory.CreateDirectory(destino);
        Arquivo(destino, "oficio.pdf", "antigo");

        var r = AnexosDoCorreio.Copiar(destino, [(a, "oficio.pdf"), (b, "oficio.pdf"), (c, "foto.jpg"), (Path.Combine(origem, "sumiu"), "x.pdf")]);

        Assert.Equal(["oficio (2).pdf", "oficio (3).pdf", "foto.jpg"], r.Salvos.Select(s => Path.GetFileName(s.Caminho)));
        Assert.Single(r.Falhas);
        Assert.Equal("antigo", File.ReadAllText(Path.Combine(destino, "oficio.pdf")));
        Assert.Equal("dois", File.ReadAllText(Path.Combine(destino, "oficio (3).pdf")));

        File.AppendAllText(r.Salvos[2].Caminho, " editado");
        var (apagados, mantidos) = AnexosDoCorreio.Desfazer(r.Salvos);

        Assert.Equal(2, apagados);
        Assert.Equal(r.Salvos[2].Caminho, Assert.Single(mantidos));
        Assert.True(File.Exists(Path.Combine(destino, "oficio.pdf")));
        Assert.False(File.Exists(Path.Combine(destino, "oficio (2).pdf")));
        Assert.True(File.Exists(Path.Combine(destino, "foto.jpg")));
    }

    [Fact]
    public void pasta_local_nao_e_rede()
    {
        Assert.False(AnexosDoCorreio.NaRede(raiz));
        Assert.True(AnexosDoCorreio.NaRede(@"\\servidor\processos"));
        Assert.False(AnexosDoCorreio.NaRede(""));
    }
}
