using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Anexos compactados no Novo relatório (pedido do usuário, 2026-11-16): o .zip, o .rar e o .7z são abertos pelo editor e cada arquivo
/// de dentro vira um anexo comum, com o destino sugerido pela regra de organização do kit.</summary>
public sealed class CompactadosTestes : IDisposable
{
    readonly string pasta = Path.Combine(Path.GetTempPath(), "pmvni-teste-compactados-" + Guid.NewGuid().ToString("N"));

    public CompactadosTestes() => Directory.CreateDirectory(pasta);

    public void Dispose()
    {
        try { Directory.Delete(pasta, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    string Zip(string nome, params (string Caminho, string Texto)[] entradas)
    {
        var caminho = Path.Combine(pasta, nome);
        using var z = ZipFile.Open(caminho, ZipArchiveMode.Create);
        foreach (var (c, t) in entradas)
        {
            using var s = z.CreateEntry(c).Open();
            s.Write(Encoding.UTF8.GetBytes(t));
        }
        return caminho;
    }

    [Fact]
    public void zip_com_pastas_e_zip_dentro_vira_arquivos_soltos_sem_lixo()
    {
        var interno = Zip("interno.zip", ("DWG/planta.dwg", "dwg"));
        var zip = Zip("Processo 123.zip",
            ("PROJETO/Prancha 01 - Implantação.pdf", "p1"),
            ("PROJETO/Prancha 02.pdf", "p2"),
            ("DOCUMENTOS/Matrícula 4512.pdf", "m"),
            ("__MACOSX/PROJETO/._Prancha 01.pdf", "lixo"),
            ("Thumbs.db", "lixo"));
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Update)) z.CreateEntryFromFile(interno, "anexos/interno.zip");

        var r = Compactados.Extrair(zip, Path.Combine(pasta, "saida"), CancellationToken.None);

        var internos = r.Arquivos.Select(a => a.Interno).ToList();
        Assert.Equal(["anexos/interno.zip/DWG/planta.dwg", "DOCUMENTOS/Matrícula 4512.pdf", "PROJETO/Prancha 01 - Implantação.pdf", "PROJETO/Prancha 02.pdf"],
            internos.Order(StringComparer.OrdinalIgnoreCase).ToList());
        Assert.All(r.Arquivos, a => Assert.True(File.Exists(a.Caminho)));
        Assert.All(r.Arquivos, a => Assert.Equal("Processo 123.zip", a.Compactado));
        Assert.Equal("p1", File.ReadAllText(r.Arquivos.Single(a => a.Interno.EndsWith("Implantação.pdf", StringComparison.Ordinal)).Caminho));
        Assert.Empty(r.Avisos);
    }

    [Fact]
    public void zip_com_nomes_repetidos_abre_tudo_e_renomeia_o_segundo()
    {
        var zip = Zip("repetidos.zip", ("Planta.pdf", "a"), ("planta.pdf", "b"), ("PROJETO/Corte.pdf", "c"));

        var r = Compactados.Extrair(zip, Path.Combine(pasta, "saida"), CancellationToken.None);

        Assert.Equal(3, r.Arquivos.Count);
        Assert.Contains(r.Arquivos, a => Path.GetFileName(a.Caminho) == "PLANTA (2).PDF");
        Assert.Equal(["a", "b"], r.Arquivos.Where(a => a.Caminho.Contains("lanta", StringComparison.OrdinalIgnoreCase)).Select(a => File.ReadAllText(a.Caminho)).Order().ToList());
    }

    [Fact]
    public void homonimos_preservam_identidade_e_reextracao_distingue_versoes()
    {
        var saida = Path.Combine(pasta, "saida");
        var zip = Zip("revisao.zip", ("planta.pdf", "A"), ("planta.pdf", "B"));
        var primeira = Compactados.Extrair(zip, saida, default);
        Assert.Contains(primeira.Avisos, aviso => aviso.Contains("se repete"));
        Assert.All(primeira.Arquivos, a => Assert.Equal("planta.pdf", a.InternoOriginal));
        Assert.Equal([1, 2], primeira.Arquivos.Select(a => a.Ordem).Order().ToArray());
        Assert.Equal(2, primeira.Arquivos.Select(a => a.Sha256).Distinct().Count());
        var identica = Compactados.Extrair(zip, saida, default);
        Assert.Equal(primeira.Arquivos.Select(a => a.Chave), identica.Arquivos.Select(a => a.Chave));
        Assert.Equal(primeira.Arquivos[0].VersaoCompactado, identica.Arquivos[0].VersaoCompactado);
        File.Delete(zip);
        Zip("revisao.zip", ("planta.pdf", "A"), ("planta.pdf", "C"));
        var alterada = Compactados.Extrair(zip, saida, default);
        Assert.NotEqual(primeira.Arquivos[0].VersaoCompactado, alterada.Arquivos[0].VersaoCompactado);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void crc_invalido_com_tamanho_preservado_descarta_a_tentativa_inteira(bool aninhado)
    {
        var zip = Path.Combine(pasta, "invalido.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var item = z.CreateEntry("valido.txt").Open()) item.Write("antes"u8);
            using var outro = z.CreateEntry("invalido.txt", CompressionLevel.NoCompression).Open();
            outro.Write("conteudo de ensaio"u8);
        }
        var bytes = File.ReadAllBytes(zip);
        var posicao = bytes.AsSpan().IndexOf("conteudo de ensaio"u8);
        Assert.True(posicao >= 0);
        bytes[posicao] ^= 1;
        File.WriteAllBytes(zip, bytes);
        var origem = zip;
        if (aninhado)
        {
            origem = Zip("fora.zip", ("outro.pdf", "anterior"));
            using var z = ZipFile.Open(origem, ZipArchiveMode.Update);
            z.CreateEntryFromFile(zip, "interno.zip");
        }
        var saida = Path.Combine(pasta, "saida");
        var ex = Assert.Throws<InvalidDataException>(() => Compactados.Extrair(origem, saida, default));
        Assert.Contains("corrompido", ex.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(saida));
    }

    [Fact]
    public void zip_com_sufixo_ja_usado_continua_a_numeracao_sem_perda()
    {
        var zip = Zip("sufixos.zip", ("planta.pdf", "a"), ("PLANTA (2).pdf", "b"), ("PLANTA.pdf", "c"), ("planta.pdf", "d"));
        var r = Compactados.Extrair(zip, Path.Combine(pasta, "saida"), CancellationToken.None);
        Assert.Equal(4, r.Arquivos.Count);
        Assert.Equal("b", File.ReadAllText(r.Arquivos.Single(a => Path.GetFileName(a.Caminho) == "PLANTA (2).PDF").Caminho));
        Assert.Equal("c", File.ReadAllText(r.Arquivos.Single(a => Path.GetFileName(a.Caminho) == "PLANTA (3).PDF").Caminho));
        Assert.Equal("d", File.ReadAllText(r.Arquivos.Single(a => Path.GetFileName(a.Caminho) == "PLANTA (4).PDF").Caminho));
    }

    [Fact]
    public void zip_encurta_componentes_longos_sem_perder_extensao_ou_sobrescrever_duplicatas()
    {
        var nome = new string('a', 246) + "📝" + new string('b', 30) + ".pdf";
        var interno = new string('p', 260) + "/" + nome;
        var zip = Zip("nomes-longos.zip", (interno, "um"), (interno, "dois"));

        var r = Compactados.Extrair(zip, Path.Combine(pasta, "saida"), CancellationToken.None);

        Assert.Equal(2, r.Arquivos.Count);
        Assert.NotEmpty(r.Avisos);
        Assert.All(r.Arquivos, a =>
        {
            Assert.All(a.Interno.Split('/'), parte => Assert.InRange(parte.Length, 1, 255));
            Assert.EndsWith(".PDF", a.Caminho);
            Assert.DoesNotContain('\uFFFD', a.Caminho);
        });
        Assert.Contains(r.Arquivos, a => Path.GetFileName(a.Caminho) == new string('A', 246) + " (2).PDF");
        Assert.Equal(["dois", "um"], r.Arquivos.Select(a => File.ReadAllText(a.Caminho)).Order().ToList());
    }

    [Fact]
    public void falha_no_segundo_zip_interno_limpa_so_a_tentativa_atual()
    {
        var saida = Path.Combine(pasta, "saida");
        var anterior = Compactados.Extrair(Zip("anterior.zip", ("manter.pdf", "original")), saida, CancellationToken.None);
        var anexado = Assert.Single(anterior.Arquivos).Caminho;
        var a = Zip("a.zip", ("1.pdf", "a"));
        var b = Zip("b.zip", ("2.pdf", "b"));
        var zip = Path.Combine(pasta, "fora.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) { z.CreateEntryFromFile(a, "a.zip"); z.CreateEntryFromFile(b, "b.zip"); }

        Assert.Throws<InvalidDataException>(() => Compactados.Extrair(zip, saida, 10000, 3, CancellationToken.None));
        Assert.Single(Directory.EnumerateDirectories(saida));
        Assert.Equal(anexado, Assert.Single(Directory.EnumerateFiles(saida, "*", SearchOption.AllDirectories)));
        Assert.Equal("original", File.ReadAllText(anexado));
    }

    [Fact]
    public void cancelar_antes_da_extracao_nao_cria_pastas()
    {
        var saida = Path.Combine(pasta, "saida");
        var zip = Zip("cancelado.zip", ("1.pdf", "a"));
        Assert.Throws<OperationCanceledException>(() => Compactados.Extrair(zip, saida, new CancellationToken(true)));
        Assert.False(Directory.Exists(saida));
    }

    [Fact]
    public void zip_com_tamanho_inconsistente_descarta_tambem_arquivos_anteriores()
    {
        var zip = Zip("incompleto.zip", ("completo.pdf", "a"), ("incompleto.pdf", "b"));
        var bytes = File.ReadAllBytes(zip);
        // Tamanho descompactado no último registro do diretório central.
        var ultimo = bytes.AsSpan().LastIndexOf("PK\x03\x04"u8);
        var registro = bytes.AsSpan().LastIndexOf("PK\x01\x02"u8);
        Assert.True(ultimo >= 0 && registro > ultimo);
        bytes[registro + 24] = 2;
        File.WriteAllBytes(zip, bytes);
        var saida = Path.Combine(pasta, "saida");
        Assert.Throws<InvalidDataException>(() => Compactados.Extrair(zip, saida, CancellationToken.None));
        Assert.Empty(Directory.EnumerateFileSystemEntries(saida));
    }

    [Fact]
    public void erro_do_tar_depois_de_um_arquivo_completo_nao_anexa_conteudo_parcial()
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "tar.exe"))) return;
        // O tar identifica o formato pelos bytes. O sufixo .7z seleciona esse leitor no Editor.
        var arquivo = Path.Combine(pasta, "truncado.7z");
        using (var fluxo = File.Create(arquivo))
        {
            using (var escritor = new TarWriter(fluxo, TarEntryFormat.Ustar, leaveOpen: true))
                foreach (var nome in new[] { "completo.pdf", "parcial.pdf" })
                    escritor.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, nome) { DataStream = new MemoryStream(new byte[1024]) });
            fluxo.SetLength(2600); // 2 cabeçalhos de 512, um arquivo de 1024 e somente 552 bytes do segundo.
        }
        var saida = Path.Combine(pasta, "saida");
        var erro = Assert.Throws<InvalidDataException>(() => Compactados.Extrair(arquivo, saida, CancellationToken.None));
        Assert.Contains("não pôde ser aberto", erro.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(saida));
    }

    [Fact]
    public void zip_com_dois_pontos_e_interrogacao_no_nome_abre_com_o_nome_limpo_e_avisa()
    {
        // 2026-11-28 (auditoria LIB-02): ":" virava fluxo alternativo do NTFS (arquivo vazio) e "?" fazia o .zip inteiro ser recusado.
        var zip = Zip("nomes.zip", ("PROJETO/Planta: térreo.pdf", "t"), ("Corte?.pdf", "c"), ("DOCS/CON.txt", "r"), ("Fim. ", "f"));

        var r = Compactados.Extrair(zip, Path.Combine(pasta, "saida"), CancellationToken.None);

        Assert.Equal(4, r.Arquivos.Count);
        var nomes = r.Arquivos.Select(a => Path.GetFileName(a.Caminho)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["CORTE_.PDF", "FIM._", "PLANTA_ TÉRREO.PDF", "_CON.TXT"], nomes);
        Assert.Equal("t", File.ReadAllText(r.Arquivos.Single(a => Path.GetFileName(a.Caminho) == "PLANTA_ TÉRREO.PDF").Caminho));
        Assert.Equal("c", File.ReadAllText(r.Arquivos.Single(a => Path.GetFileName(a.Caminho) == "CORTE_.PDF").Caminho));
        Assert.Equal(4, r.Avisos.Count(a => a.Contains("não aceita em nomes", StringComparison.Ordinal)));
    }

    [Fact]
    public void compactado_dentro_de_compactado_gasta_o_mesmo_orcamento_de_bytes()
    {
        // 2026-11-28 (auditoria LIB-03): cada .zip de dentro começava a conta do zero. Cada um cabe sozinho no limite; os dois juntos, não.
        var a = Zip("a.zip", ("a.txt", new string('a', 600)));
        var b = Zip("b.zip", ("b.txt", new string('b', 600)));
        var zip = Path.Combine(pasta, "fora.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) { z.CreateEntryFromFile(a, "a.zip"); z.CreateEntryFromFile(b, "b.zip"); }
        Assert.Equal(2, Compactados.Extrair(a, Path.Combine(pasta, "s0"), 1000, 100, CancellationToken.None).Arquivos.Count +
            Compactados.Extrair(b, Path.Combine(pasta, "s1"), 1000, 100, CancellationToken.None).Arquivos.Count);

        var e = Assert.Throws<InvalidDataException>(() => Compactados.Extrair(zip, Path.Combine(pasta, "saida"), 1000, 100, CancellationToken.None));
        Assert.StartsWith("fora.zip passa de 1000 bytes descompactado", e.Message);
    }

    [Fact]
    public void compactado_dentro_de_compactado_gasta_o_mesmo_orcamento_de_arquivos()
    {
        var a = Zip("a.zip", ("1.txt", "1"), ("2.txt", "2"));
        var b = Zip("b.zip", ("3.txt", "3"), ("4.txt", "4"));
        var zip = Path.Combine(pasta, "fora.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) { z.CreateEntryFromFile(a, "a.zip"); z.CreateEntryFromFile(b, "b.zip"); }

        // 2 compactados + 4 arquivos de dentro = 6 > 5 (antes: 2 no de fora e 2 em cada um de dentro, tudo abaixo de 5).
        var e = Assert.Throws<InvalidDataException>(() => Compactados.Extrair(zip, Path.Combine(pasta, "saida"), 1L << 30, 5, CancellationToken.None));
        Assert.StartsWith("fora.zip tem mais de 5 arquivos", e.Message);
        Assert.Equal(4, Compactados.Extrair(zip, Path.Combine(pasta, "saida2"), 1L << 30, 6, CancellationToken.None).Arquivos.Count);
    }

    [Fact]
    public void limpeza_so_recolhe_extracoes_identificadas_liberadas_e_antigas()
    {
        var raiz = Path.Combine(pasta, "temporarios");
        var data = DateTime.UtcNow.AddDays(-3);
        string Criar(string? nome = null, bool marcada = true)
        {
            var d = Path.Combine(raiz, nome ?? Guid.NewGuid().ToString("N"));
            var subpasta = Directory.CreateDirectory(Path.Combine(d, Guid.NewGuid().ToString("N")));
            File.WriteAllText(Path.Combine(subpasta.FullName, "projeto.pdf"), "amostra");
            if (marcada) File.WriteAllText(Path.Combine(d, ".pmvni-sessao"), "");
            Directory.SetLastWriteTimeUtc(d, data);
            return d;
        }
        var ativa = Criar();
        var outraJanela = Criar();
        var antiga = Criar();
        var semMarca = Criar(marcada: false);
        var alheia = Criar("outra-pasta");
        var avulso = Criar();
        File.WriteAllText(Path.Combine(avulso, "guardar.txt"), "guardar");
        Directory.SetLastWriteTimeUtc(avulso, data);
        var recente = Criar();
        Directory.SetLastWriteTimeUtc(recente, DateTime.UtcNow);

        using (File.Open(Path.Combine(outraJanela, ".pmvni-sessao"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Compactados.LimparAntigosEm(raiz, TimeSpan.FromDays(1), ativa + Path.DirectorySeparatorChar);

        Assert.False(Directory.Exists(antiga));
        foreach (var preservada in new[] { ativa, outraJanela, semMarca, alheia, avulso, recente })
            Assert.Equal("amostra", File.ReadAllText(Directory.GetFiles(preservada, "projeto.pdf", SearchOption.AllDirectories).Single()));
        Assert.Equal("guardar", File.ReadAllText(Path.Combine(avulso, "guardar.txt")));
        Compactados.LimparAntigosEm(raiz, TimeSpan.FromDays(1), ativa);
        Assert.False(Directory.Exists(outraJanela));
    }

    [Fact]
    public void descarte_so_aceita_o_exemplar_temporario_devolvido_pela_propria_sessao()
    {
        var raiz = Path.Combine(pasta, "temporarios");
        using var sessao = new Compactados.Sessao(raiz);
        using var outra = new Compactados.Sessao(raiz);
        var zip = Zip("arquivos.zip", ("projeto.pdf", "documento"));
        var primeiro = Assert.Single(sessao.Extrair(zip, CancellationToken.None).Arquivos);
        var repetido = Assert.Single(sessao.Extrair(zip, CancellationToken.None).Arquivos);

        outra.Descartar(primeiro);
        sessao.Descartar(primeiro with { Caminho = zip });
        sessao.Descartar(primeiro with { });
        Assert.True(File.Exists(primeiro.Caminho));
        Assert.True(File.Exists(zip));

        sessao.Descartar(repetido);
        sessao.Descartar(repetido);
        Assert.False(File.Exists(repetido.Caminho));
        Assert.Equal("documento", File.ReadAllText(primeiro.Caminho));
        Assert.True(File.Exists(zip));
    }

    [Fact]
    public void outra_janela_nao_perde_anexos_mesmo_aberta_ha_dias_e_limpa_ao_fechar()
    {
        var raiz = Path.Combine(pasta, "temporarios");
        using var sessao = new Compactados.Sessao(raiz);
        var zip = Zip("anexo.zip", ("projeto.pdf", "projeto de exemplo"));
        var extraido = Assert.Single(sessao.Extrair(zip, CancellationToken.None).Arquivos);
        Directory.SetLastWriteTimeUtc(sessao.Caminho, DateTime.UtcNow.AddDays(-3));
        Compactados.LimparAntigosEm(raiz, TimeSpan.FromDays(1));
        Assert.Equal("projeto de exemplo", File.ReadAllText(extraido.Caminho));
        using var cancelar = new CancellationTokenSource();
        cancelar.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => sessao.Extrair(zip, cancelar.Token));
        Assert.True(File.Exists(extraido.Caminho));

        sessao.Dispose();
        Assert.False(Directory.Exists(sessao.Caminho));
        Assert.ThrowsAny<OperationCanceledException>(() => sessao.Extrair(zip, CancellationToken.None));
        Assert.False(Directory.Exists(sessao.Caminho));
        Assert.True(File.Exists(zip));
    }

    [Fact]
    public void zip_com_caminho_que_sai_da_pasta_e_recusado()
    {
        var zip = Zip("malicioso.zip", ("../../fora.txt", "x"));
        var e = Assert.Throws<InvalidDataException>(() => Compactados.Extrair(zip, Path.Combine(pasta, "saida"), CancellationToken.None));
        Assert.Contains("sai da pasta", e.Message);
        Assert.False(File.Exists(Path.Combine(pasta, "fora.txt")));
    }

    [Fact]
    public void arquivo_corrompido_da_mensagem_clara()
    {
        var falso = Path.Combine(pasta, "quebrado.zip");
        File.WriteAllText(falso, "isto não é um zip");
        var e = Assert.Throws<InvalidDataException>(() => Compactados.Extrair(falso, Path.Combine(pasta, "saida"), CancellationToken.None));
        Assert.StartsWith("quebrado.zip não pôde ser aberto", e.Message);
    }

    [Fact]
    public void sete_zip_abre_pelo_tar_do_windows()
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar)) return;   // Windows sem tar.exe: o editor avisa (coberto pela mensagem); nada a testar aqui
        var origem = Path.Combine(pasta, "origem");
        Directory.CreateDirectory(Path.Combine(origem, "PROJETO"));
        File.WriteAllText(Path.Combine(origem, "PROJETO", "corte.pdf"), "c");
        File.WriteAllText(Path.Combine(origem, "requerimento.pdf"), "r");
        var arquivo = Path.Combine(pasta, "envio.7z");
        var si = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = origem };
        foreach (var a in new[] { "--format", "7zip", "-c", "-f", arquivo, "PROJETO", "requerimento.pdf" }) si.ArgumentList.Add(a);
        using (var p = Process.Start(si)!) p.WaitForExit();
        if (!File.Exists(arquivo)) return;   // tar.exe antigo, sem gravação de 7z

        var r = Compactados.Extrair(arquivo, Path.Combine(pasta, "saida"), CancellationToken.None);
        Assert.Equal(["PROJETO/corte.pdf", "requerimento.pdf"], r.Arquivos.Select(x => x.Interno).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["c", "r"], r.Arquivos.Select(x => File.ReadAllText(x.Caminho)).Order().ToArray());
        foreach (var (bytes, arquivos) in new[] { (1, 2), (2, 1) })
        {
            var destino = Path.Combine(pasta, "restrito");
            Assert.Throws<InvalidDataException>(() => Compactados.Extrair(arquivo, destino, bytes, arquivos, default));
            Assert.Empty(Directory.EnumerateFileSystemEntries(destino));
        }
    }

    [Theory]
    [InlineData("DOCUMENTOS/qualquer.pdf", DestinoAnexo.Documento)]
    [InlineData("Matrícula 4512.pdf", DestinoAnexo.Documento)]
    [InlineData("RRT assinado.pdf", DestinoAnexo.Documento)]
    [InlineData("ART_projeto.pdf", DestinoAnexo.Documento)]
    [InlineData("Requerimento.pdf", DestinoAnexo.Documento)]
    [InlineData("memorial descritivo.pdf", DestinoAnexo.Documento)]
    [InlineData("PROJETO/Prancha 01.pdf", DestinoAnexo.ProjetoInicial)]
    [InlineData("planta baixa.dwg", DestinoAnexo.ProjetoInicial)]
    [InlineData("IMG_4680.JPEG", DestinoAnexo.ProjetoInicial)]
    [InlineData("parte superior.pdf", DestinoAnexo.ProjetoInicial)]   // "art" só como palavra inteira
    public void destino_sugerido_segue_a_regra_do_kit(string interno, DestinoAnexo esperado) =>
        Assert.Equal(esperado, Compactados.SugerirDestino(interno, DestinoAnexo.ProjetoInicial));

    [Fact]
    public void reconhece_as_extensoes_compactadas()
    {
        Assert.True(Compactados.EhCompactado(@"C:\x\projeto.ZIP"));
        Assert.True(Compactados.EhCompactado("a.rar"));
        Assert.True(Compactados.EhCompactado("a.7z"));
        Assert.False(Compactados.EhCompactado("a.pdf"));
        Assert.False(Compactados.EhCompactado("a.dwg"));
    }
}
