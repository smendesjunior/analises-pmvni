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

    [Theory]
    [InlineData("RE: 0045 / 2025", "Encaminho também o processo 81/2026", 45, 2025)]
    [InlineData("Análise de projeto · Processo nº 321-2026", null, 321, 2026)]
    [InlineData("Processo 321/2026, proc. 00321 - 2026", "", 321, 2026)]
    [InlineData("Análise de projeto", "Em 14/12/2026, sobre o protocolo n° 0076 / 2025.", 76, 2025)]
    [InlineData(null, "Segue o processo administrativo n.º123/2026.", 123, 2026)]
    [InlineData("Decreto 321/2026", "Atualização do proc. 987/2026", 987, 2026)]
    public void lista_prioriza_assunto_e_aceita_referencia_explicita_na_previa(
        string? assunto, string? previa, int numero, int ano) =>
        Assert.Equal((numero, ano), AnexosDoCorreio.DaLista(assunto, previa));

    [Theory]
    [InlineData("Vistoria 07 / 02 / 2026", "Reagendada para 11/12/2026")]
    [InlineData("Reunião", "Pendências de 12/2026 e orçamento 34/2026")]
    [InlineData("Lei nº 1.382/2020", null)]
    [InlineData("Ofício n° 9/2026", null)]
    [InlineData("Processos 10/2026 e 15/2026", "Processo 10/2026")]
    [InlineData("Processo 10-2026 e processo 15/2026", null)]
    [InlineData("", "Processo 10/2026 e protocolo nº 15-2026")]
    [InlineData("", "Processo 10/2026 e 15/2026")]
    [InlineData("Processo 0000/2026", null)]
    [InlineData(null, null)]
    public void lista_nao_sugere_datas_normas_nem_referencias_ambiguas(string? assunto, string? previa) =>
        Assert.Null(AnexosDoCorreio.DaLista(assunto, previa));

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
    public void desfazer_preserva_alteracao_de_mesmo_tamanho_e_mesma_data()
    {
        var origem = Arquivo(raiz, "origem", "primeira");
        var pasta = Pasta("processo");
        var gravado = Assert.Single(AnexosDoCorreio.Copiar(pasta, [(origem, "planta.pdf")]).Salvos);
        File.WriteAllText(gravado.Caminho, "revisada");
        File.SetLastWriteTimeUtc(gravado.Caminho, gravado.AlteradoUtc);
        Assert.Equal(gravado.Tamanho, new FileInfo(gravado.Caminho).Length);
        Assert.Equal(gravado.AlteradoUtc, File.GetLastWriteTimeUtc(gravado.Caminho));

        var (apagados, mantidos) = AnexosDoCorreio.Desfazer([gravado]);
        Assert.Equal(0, apagados);
        Assert.Equal(gravado.Caminho, Assert.Single(mantidos));
        Assert.Equal("revisada", File.ReadAllText(gravado.Caminho));
        Assert.Equal("primeira", File.ReadAllText(origem));
    }

    [Fact]
    public void desfazer_nao_apaga_com_outra_edicao_aberta()
    {
        var origem = Arquivo(raiz, "origem", "rascunho");
        var pasta = Pasta("processo");
        var gravado = Assert.Single(AnexosDoCorreio.Copiar(pasta, [(origem, "folha.pdf")]).Salvos);
        using (File.Open(gravado.Caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            var (apagados, mantidos) = AnexosDoCorreio.Desfazer([gravado]);
            Assert.Equal(0, apagados);
            Assert.Equal(gravado.Caminho, Assert.Single(mantidos));
        }
        Assert.Equal("rascunho", File.ReadAllText(gravado.Caminho));
        Assert.Equal(1, AnexosDoCorreio.Desfazer([gravado]).Apagados);
    }

    [Fact]
    public void cancelamento_antes_do_lote_nao_cria_pasta()
    {
        var origem = Arquivo(raiz, "origem");
        var destino = Path.Combine(raiz, "nao-iniciar");
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnexosDoCorreio.Copiar(destino, [(origem, "planta.pdf")], new CancellationToken(true)));
        Assert.False(Directory.Exists(destino));
    }

    [Fact]
    public void caminho_na_raiz_do_volume_e_igualdade_com_barra_final()
    {
        var volume = Path.GetPathRoot(raiz)!;
        Assert.True(AnexosDoCorreio.Dentro(volume, raiz));
        Assert.False(AnexosDoCorreio.Dentro(volume, volume));
        Assert.False(AnexosDoCorreio.Dentro(raiz, raiz + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void conferencia_suspende_destino_se_a_pasta_de_processos_mudar()
    {
        var anterior = Pasta("entrada");
        var nova = Pasta("outra");
        var processo = Pasta("entrada", "exemplo");
        var destino = Path.Combine(processo, "documentos");
        AnexosDoCorreio.ValidarDestino(anterior, anterior + Path.DirectorySeparatorChar, processo, destino);
        Assert.Throws<IOException>(() => AnexosDoCorreio.ValidarDestino(anterior, nova, processo, destino));
        Assert.Throws<IOException>(() => AnexosDoCorreio.ValidarDestino(nova, nova, processo, destino));
        Assert.Throws<IOException>(() => AnexosDoCorreio.ValidarDestino(anterior, anterior, processo, Path.Combine(anterior, "vizinha")));
        Assert.False(Directory.Exists(destino));
    }

    [Fact]
    public void copias_simultaneas_conservam_todas_as_versoes_e_desfazem_separado()
    {
        var pasta = Pasta("paralelo");
        var fontes = Enumerable.Range(0, 8).Select(i => Arquivo(raiz, $"fonte-{i}", $"documento-{i}")).ToArray();
        var lotes = new CopiaDeAnexos[fontes.Length];
        Parallel.For(0, fontes.Length, i => lotes[i] = AnexosDoCorreio.Copiar(pasta, [(fontes[i], "projeto.pdf")]));
        var salvos = lotes.Select(l => Assert.Single(l.Salvos)).ToArray();
        Assert.Equal(fontes.Length, Directory.GetFiles(pasta).Length);
        Assert.Equal(fontes.Select(File.ReadAllText), salvos.Select(x => File.ReadAllText(x.Caminho)));
        Assert.Equal(1, AnexosDoCorreio.Desfazer([salvos[0]]).Apagados);
        Assert.All(salvos.Skip(1), x => Assert.True(File.Exists(x.Caminho)));
        Assert.Equal(fontes.Length - 1, AnexosDoCorreio.Desfazer(salvos.Skip(1)).Apagados);
        Assert.Empty(Directory.GetFiles(pasta));
    }

    [Fact]
    public void desfazer_nao_aceita_apenas_tamanho_e_data_sem_a_prova_da_copia()
    {
        var arquivo = Arquivo(raiz, "planta.pdf", "documento");
        var info = new FileInfo(arquivo);
        var semProva = new ArquivoSalvo(arquivo, info.Length, info.LastWriteTimeUtc);
        var (apagados, mantidos) = AnexosDoCorreio.Desfazer([semProva]);
        Assert.Equal(0, apagados);
        Assert.Equal(arquivo, Assert.Single(mantidos));
        Assert.True(File.Exists(arquivo));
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
