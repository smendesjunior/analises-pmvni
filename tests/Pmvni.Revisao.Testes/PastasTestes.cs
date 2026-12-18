using System.Diagnostics;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Serviço de pastas (Tarefa 12): processos, despachos e abertura externa, sobre árvores fictícias em tests/corpus/processos.</summary>
public class PastasTestes
{
    [Fact]
    public void Migracao_e_limpeza_nao_percorrem_atalho_para_outro_perfil()
    {
        using var pasta = Ambiente.PastaDeTeste("perfil-juncao");
        var externo = Directory.CreateDirectory(Path.Combine(pasta, "externo")).FullName;
        var local = Directory.CreateDirectory(Path.Combine(pasta, "local")).FullName;
        var antigo = Directory.CreateDirectory(Path.Combine(local, "legislacao")).FullName;
        var temporarios = Directory.CreateDirectory(Path.Combine(local, "PMVNI/Temporarios")).FullName;
        var outro = Path.Combine(externo, "arquivo.tmp");
        File.WriteAllText(outro, "preservar");
        File.WriteAllText(Path.Combine(externo, "outra.pdf"), "fora do acervo");
        File.WriteAllText(Path.Combine(antigo, "lei.pdf"), "amostra");
        CriarJuncao(Path.Combine(antigo, "atalho"), externo);
        CriarJuncao(Path.Combine(temporarios, "atalho"), externo);
        var r = Pmvni.Composicao.Web.PastaDados.Migrar(local, Path.Combine(pasta, "destino"));
        Assert.Equal("amostra", File.ReadAllText(Path.Combine(r.Legislacao, "lei.pdf")));
        Assert.Empty(Directory.GetDirectories(r.Legislacao));
        Pmvni.App.LimpezaDeTemporarios.Executar(local, DateTime.UtcNow.AddDays(50));
        Assert.Equal("preservar", File.ReadAllText(outro));
    }

    [Fact]
    public void Limpeza_semanal_preserva_arquivos_em_uso_documentos_e_temporarios_recentes()
    {
        using var pasta = Ambiente.PastaDeTeste("temporarios-isolados");
        var temporarios = Directory.CreateDirectory(Path.Combine(pasta, "PMVNI/Temporarios")).FullName;
        var agora = DateTime.UtcNow;
        string Criar(string nome, int dias)
        {
            var caminho = Path.Combine(temporarios, nome);
            File.WriteAllText(caminho, "teste");
            File.SetLastWriteTimeUtc(caminho, agora.AddDays(-dias));
            return caminho;
        }
        var bloqueado = Criar("em-uso.tmp", 50);
        var recente = Criar("recente.temp", 1);
        var original = Criar("relatorio.pdf", 90);
        var antigo = Criar("antigo.TMP", 31);
        using (File.OpenRead(bloqueado)) Pmvni.App.LimpezaDeTemporarios.Executar(pasta, agora);
        Assert.False(File.Exists(antigo));
        Pmvni.App.LimpezaDeTemporarios.Executar(pasta, agora.AddDays(6));
        Assert.True(File.Exists(bloqueado));
        Pmvni.App.LimpezaDeTemporarios.Executar(pasta, agora.AddDays(7));
        Assert.False(File.Exists(bloqueado));
        Assert.True(File.Exists(recente));
        Assert.True(File.Exists(original));
    }

    [Fact]
    public void Consulta_qgis_nao_percorre_juncao_de_outro_processo()
    {
        using var pasta = Ambiente.PastaDeTeste("qgis-juncao");
        var raiz = Directory.CreateDirectory(Path.Combine(pasta, "processo")).FullName;
        var outro = Directory.CreateDirectory(Path.Combine(pasta, "outro")).FullName;
        File.WriteAllText(Path.Combine(outro, "EVIDENCIA_QGIS.json"), """{"inscricao":"01011180077001"}""");
        CriarJuncao(Path.Combine(raiz, "atalho"), outro);
        Assert.Null(Pmvni.App.DetectorProcesso.Inscricao(raiz));
    }

    [Fact]
    public void Sem_categorias_anteriores_apenas_pecas_atuais_de_projeto_e_documentos()
    {
        using var pasta = Ambiente.PastaDeTeste("pecas-iniciais");
        var processo = Processos.DaPasta(pasta);
        string[] atuais = ["PROJETO/folha 01.pdf", "DOCUMENTOS/Relatório ambiental.pdf"];
        foreach (var nome in atuais.Concat(["PROJETO/backup/anterior.pdf", "PROJETO/RELATORIO_01.pdf",
            "DOCUMENTOS/.pmvni-ai/dados.json", "DOCUMENTOS/local-cache/arquivo.pdf", "DOCUMENTOS/antigo.pmvrel"]))
        {
            var caminho = Path.Combine(pasta, nome);
            Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
            File.WriteAllText(caminho, "amostra");
        }
        var pecas = Processos.PecasParaAnalise(processo, new HashSet<string>(), default);
        Assert.Equal(atuais.Order(), pecas.Select(a => a.Relativo.Replace('\\', '/')).Order());
    }

    static string Raiz => Ambiente.Corpus("processos");

    static Processo Achar(string inicio) =>
        Processos.Listar(Raiz, CancellationToken.None).Itens.Single(p => p.NomePasta.StartsWith(inicio, StringComparison.Ordinal));

    static void CopiarArvore(string origem, string destino)
    {
        Directory.CreateDirectory(destino);
        foreach (var d in Directory.GetDirectories(origem, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destino, Path.GetRelativePath(origem, d)));
        foreach (var f in Directory.GetFiles(origem, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(destino, Path.GetRelativePath(origem, f)));
    }

    [Fact]
    public void selecao_pela_categoria_consulta_apenas_as_pecas_faltantes()
    {
        var raiz = Directory.CreateTempSubdirectory("pmvni-categorias-").FullName;
        try
        {
            var processo = new Processo(raiz, "Fictício", null, null, null);
            string[] nomes = ["PROJETOS/REVISAO 01/planta.pdf", "DOCUMENTOS/BCI/digitalizacao.pdf",
                "DOCUMENTOS/ART-RRT/digitalizacao.pdf", "DOCUMENTOS/espelho cadastral.pdf",
                "DOCUMENTOS/matrícula.pdf", "DOCUMENTOS DE PROTOCOLO/autorizacao.docx",
                ".pmvni-ai/rascunho.pdf", "DESPACHO 01 - 2099-01-01/parecer.pdf"];
            foreach (var nome in nomes)
            {
                var caminho = Path.Combine(raiz, nome);
                Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
                File.WriteAllText(caminho, "fictício");
            }
            var atendidas = new HashSet<string> { "projetos", "bci", "outros_documentos" };
            var faltantes = Processos.PecasParaAnalise(processo, atendidas, default);
            Assert.Equal(new[] { "digitalizacao.pdf", "matrícula.pdf" }, faltantes.Select(p => Path.GetFileName(p.Relativo)).Order());
            Assert.Contains(faltantes, p => p.Relativo.Contains("ART-RRT"));
            atendidas.UnionWith(["art_rrt", "escritura_certidao"]);
            Assert.Empty(Processos.PecasParaAnalise(processo, atendidas, new CancellationToken(canceled: true)));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public void busca_complementar_separa_historico_e_pacotes_das_pecas_vigentes()
    {
        using var pasta = Ambiente.PastaDeTeste("pastas-pecas-vigentes");
        var processo = Processos.DaPasta(pasta);
        string[] vigentes = ["RELATÓRIO DE SONDAGEM.pdf", "DOCUMENTOS/Relatório ambiental.pdf",
            "DOCUMENTOS/ART-RRT/assinada.pdf", "PROJETO/PROJETO-01.pdf"];
        string[] historico = ["DESPACHO_10.pdf", "PARECER_TECNICO_01.pdf", "RELATORIO_12.pdf", "RELATÓRIO-10.pdf",
            "relatorio.rpmvni", "antigo.pmvrel", "DESPACHO_02_2099-01-01/copia.pdf",
            "RELATORIO 03 - 2099-03-10 - CONFERENCIA/imagem.png", "RELATÓRIO_1_2099-04-03/figura.jpg",
            "DESPACHO 03 - 2099-05-02/anexo.pdf", "DOCUMENTOS/.pmvni-ai/controle.json"];
        foreach (var nome in vigentes.Concat(historico))
        {
            var caminho = Path.Combine(pasta, nome);
            Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
            File.WriteAllText(caminho, "amostra");
        }
        var pecas = Processos.PecasParaAnalise(processo, new HashSet<string> { "bci" }, default);
        Assert.Equal(vigentes.Order(), pecas.Select(a => a.Relativo.Replace('\\','/')).Order());
        File.SetLastWriteTimeUtc(Path.Combine(pasta, vigentes[0]), new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.NotEqual(Path.Combine(pasta, vigentes[0]), Processos.UltimoEmitido(pasta, default));
    }

    [Fact]
    public void reanalise_ordena_pela_data_da_etapa_mesmo_com_sublinhado_e_rejeita_minutas()
    {
        using var pasta = Ambiente.PastaDeTeste("pastas-ultimo-emitido");
        string Criar(string nome, int dia)
        {
            var caminho = Path.GetFullPath(Path.Combine(pasta, nome));
            Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
            File.WriteAllText(caminho, "documento de ensaio");
            File.SetLastWriteTimeUtc(caminho, new DateTime(2098, 1, dia, 12, 0, 0, DateTimeKind.Utc));
            return caminho;
        }
        Criar("DESPACHO 01 - 2099-01-10/DESPACHO 01.pdf", 30);
        Criar("DESPACHO_02_2099-01-11/DESPACHO_02.docx", 20);
        var ultimo = Criar("DESPACHO_02_2099-01-11/DESPACHO_02.pdf", 10);
        Criar("DESPACHO 03 - 2099-01-12/DESPACHO_MINUTA.pdf", 28);
        Assert.Equal(ultimo, Processos.UltimoEmitido(pasta, default));
        Assert.Throws<OperationCanceledException>(() => Processos.UltimoEmitido(Path.Combine(pasta, "ausente"), new CancellationToken(true)));
    }

    [Fact]
    public void leitura_das_pecas_nao_atravessa_uma_juncao_entre_subpastas()
    {
        using var pasta = Ambiente.PastaDeTeste("pecas-juncao");
        var raiz = Directory.CreateDirectory(Path.Combine(pasta, "processo")).FullName;
        var projeto = Directory.CreateDirectory(Path.Combine(raiz, "PROJETO")).FullName;
        var alvo = Directory.CreateDirectory(Path.Combine(pasta, "outro-processo")).FullName;
        File.WriteAllText(Path.Combine(alvo, "outro.pdf"), "externo");
        File.WriteAllText(Path.Combine(projeto, "folha.pdf"), "fictício");
        CriarJuncao(Path.Combine(projeto, "atalho"), alvo);
        var processo = Processos.DaPasta(raiz);
        var detalhe = Processos.Detalhar(processo, default);
        Assert.EndsWith("folha.pdf", Assert.Single(detalhe.Projeto).Relativo);
        var pecas = Processos.PecasParaAnalise(processo, new HashSet<string> { "bci" }, default);
        Assert.EndsWith("folha.pdf", Assert.Single(pecas).Relativo);
    }

    [Fact]
    public void processos_mais_recentes_primeiro()
    {
        var r = Processos.Listar(Raiz, CancellationToken.None);
        Assert.Empty(r.Avisos);
        Assert.Equal(new[]
        {
            "0012-2099 - BELTRANO DE EXEMPLO (FICTICIO)", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)",
            "pasta fora do padrao", "0007 - 2098 - CICLANO DE EXEMPLO (FICTICIO)",
        }, r.Itens.Select(p => p.NomePasta));
        Assert.Equal((12, 2099, "BELTRANO DE EXEMPLO (FICTICIO)"), (r.Itens[0].Numero, r.Itens[0].Ano, r.Itens[0].Requerente));
    }

    [Fact]
    public void nome_fora_do_padrao_vem_como_veio()
    {
        var p = Achar("pasta fora");
        Assert.Null(p.Numero);
        Assert.Null(p.Ano);
        Assert.Null(p.Requerente);
        Assert.Equal("pasta fora do padrao", p.NomePasta);
    }

    [Fact]
    public void filtro_por_numero_e_nome_sem_acento()
    {
        var todos = Processos.Listar(Raiz, CancellationToken.None).Itens;
        Assert.Equal(new[] { 12 }, todos.Where(p => Processos.Filtrar(p, "12")).Select(p => p.Numero!.Value));
        Assert.Equal(new[] { 1 }, todos.Where(p => Processos.Filtrar(p, "fulano")).Select(p => p.Numero!.Value));
        Assert.Equal(new[] { 1 }, todos.Where(p => Processos.Filtrar(p, "FÚLANO")).Select(p => p.Numero!.Value));
        Assert.Equal(4, todos.Count(p => Processos.Filtrar(p, "  ")));
    }

    /// <summary>1.0.0: número completo e parcial, com ano e em vários formatos, ano sozinho, nome parcial, acentos, sem resultado.</summary>
    [Fact]
    public void filtro_por_numero_ano_e_requerente_em_varios_formatos()
    {
        var p = new Processo(@"C:\P\2026\15004 - 2026 - JOSÉ DA SILVA", "15004 - 2026 - JOSÉ DA SILVA", 15004, 2026, "JOSÉ DA SILVA");
        var q = new Processo(@"C:\P\2025\0007 - 2025 - MARIA ÂNGELA", "0007 - 2025 - MARIA ÂNGELA", 7, 2025, "MARIA ÂNGELA");
        var fora = new Processo(@"C:\P\outros\pasta antiga 2019", "pasta antiga 2019", null, null, null);
        Processo[] todos = [p, q, fora];
        string[] Achar(string termo) => todos.Where(x => Processos.Filtrar(x, termo)).Select(x => x.NomePasta).ToArray();
        foreach (var termo in new[] { "15004", "1500", "5004", "15004/2026", "15004-2026", "15004 / 2026", "15.004/2026", "15004 2026" })
            Assert.Equal([p.NomePasta], Achar(termo));
        Assert.Equal([q.NomePasta], Achar("0007"));
        Assert.Equal([q.NomePasta], Achar("7/2025"));
        Assert.Equal([p.NomePasta], Achar("2026"));
        Assert.Equal([q.NomePasta], Achar("2025"));
        Assert.Equal([fora.NomePasta], Achar("2019"));
        Assert.Equal([p.NomePasta], Achar("jose"));
        Assert.Equal([p.NomePasta], Achar("José da"));
        Assert.Equal([p.NomePasta], Achar("silva 2026"));
        Assert.Equal([q.NomePasta], Achar("angela"));
        Assert.Equal([q.NomePasta], Achar("MARIA ÂNGELA"));
        Assert.Equal([fora.NomePasta], Achar("antiga"));
        Assert.Empty(Achar("silva 2025"));
        Assert.Empty(Achar("99999"));
        Assert.Empty(Achar("ninguém"));
        Assert.Equal(3, Achar("").Length);
    }

    [Fact]
    public void detalhe_acha_analise_da_ia_e_despachos()
    {
        var d = Processos.Detalhar(Achar("0001"), CancellationToken.None);
        Assert.Empty(d.Avisos);
        var rel = Assert.Single(d.Relatorios);
        Assert.Equal(TipoRelatorio.AnaliseIa, rel.Tipo);
        Assert.EndsWith("dados_0001.json", rel.Caminho);
        Assert.Equal(new[] { (2, new DateOnly(2099, 2, 20), TipoDespacho.Aprovacao, 1), (1, new DateOnly(2099, 1, 15), TipoDespacho.Correcao, 2) },
            d.Despachos.Select(x => (x.Numero, x.Data, x.Tipo, x.Arquivos.Count)));
        Assert.Equal(new[] { "ARQ 01-03.pdf", "script.cmd" }, d.Projeto.Select(a => Path.GetFileName(a.Relativo)));
        Assert.Equal(new[] { "ART.pdf" }, d.Documentos.Select(a => Path.GetFileName(a.Relativo)));
    }

    [Fact]
    public void pmvrel_na_pasta_do_processo_aparece_como_pacote()
    {
        using var t = Ambiente.PastaDeTeste("pastas-pmvrel");
        CopiarArvore(Raiz, t);
        var p = Processos.Listar(t, CancellationToken.None).Itens.Single(x => x.Numero == 1);
        File.WriteAllText(Path.Combine(p.Pasta, "Relatorio_0001_2099.rpmvni"), "x");
        var d = Processos.Detalhar(p, CancellationToken.None);
        Assert.Equal(2, d.Relatorios.Count);
        Assert.Contains(d.Relatorios, r => r.Tipo == TipoRelatorio.Pacote && r.Caminho.EndsWith("Relatorio_0001_2099.rpmvni"));
        Assert.Contains(d.Relatorios, r => r.Tipo == TipoRelatorio.AnaliseIa);
        Assert.True(d.Relatorios[0].AlteradoUtc >= d.Relatorios[1].AlteradoUtc);
    }

    [Fact]
    public void nome_de_importacao_nao_sobrescreve()
    {
        using var t = Ambiente.PastaDeTeste("pastas-importacao");
        CopiarArvore(Raiz, t);
        var p = Processos.Listar(t, CancellationToken.None).Itens.Single(x => x.Numero == 1);
        // Desde 2026-11-16 o relatório fica na pasta da etapa (DESPACHO NN - AAAA-MM-DD), pela regra do kit.
        var hoje = new DateOnly(2099, 3, 10);
        var etapa = Path.Combine(p.Pasta, "RELATÓRIO 01 - 2099-03-10");
        var primeiro = Processos.NomeImportacao(p, null, hoje);
        Assert.Equal(Path.Combine(etapa, "RELATORIO_0001_2099.RPMVNI"), primeiro);
        File.WriteAllText(primeiro, "x");
        Assert.Equal(Path.Combine(etapa, "RELATORIO_0001_2099_2.RPMVNI"), Processos.NomeImportacao(p, null, hoje));

        var fora = Processos.Listar(t, CancellationToken.None).Itens.Single(x => x.Numero is null);
        var etapaFora = Path.Combine(fora.Pasta, "RELATÓRIO 01 - 2099-03-10");
        Assert.Equal(Path.Combine(etapaFora, "RELATORIO_9001_2026.RPMVNI"), Processos.NomeImportacao(fora, "9001/2026", hoje));
        Assert.Equal(Path.Combine(etapaFora, "RELATORIO.RPMVNI"), Processos.NomeImportacao(fora, null, hoje));
    }

    [Fact]
    public void despachos_de_todos_por_data()
    {
        var procs = Processos.Listar(Raiz, CancellationToken.None).Itens;
        var r = Despachos.Listar(procs, CancellationToken.None);
        Assert.Empty(r.Avisos);
        Assert.Equal(new[]
        {
            (new DateOnly(2099, 3, 5), TipoDespacho.NaoIdentificado), (new DateOnly(2099, 2, 20), TipoDespacho.Aprovacao),
            (new DateOnly(2099, 1, 15), TipoDespacho.Correcao), (new DateOnly(2098, 3, 2), TipoDespacho.Aprovacao),
        }, r.Itens.Select(d => (d.Data, d.Tipo)));
        Assert.All(r.Itens, d => Assert.NotNull(d.Processo));
    }

    [Fact]
    public void filtro_de_despachos_pelo_nome_do_arquivo_sem_caixa_nem_acento()
    {
        var todos = Despachos.Listar(Processos.Listar(Raiz, CancellationToken.None).Itens, CancellationToken.None).Itens;
        Assert.Equal(4, todos.Count(d => Despachos.Filtrar(d, "")));
        Assert.Equal(4, todos.Count(d => Despachos.Filtrar(d, "   ")));
        // "aprovação" casa com DESPACHO_APROVACAO_*.pdf (os dois de aprovação), nada mais.
        Assert.Equal(new[] { new DateOnly(2099, 2, 20), new DateOnly(2098, 3, 2) }, todos.Where(d => Despachos.Filtrar(d, "aprovação")).Select(d => d.Data));
        Assert.Equal(new[] { new DateOnly(2099, 1, 15) }, todos.Where(d => Despachos.Filtrar(d, "CORREÇÃO")).Select(d => d.Data));
        Assert.Equal(new[] { new DateOnly(2099, 3, 5) }, todos.Where(d => Despachos.Filtrar(d, "oficio_0012")).Select(d => d.Data));
        Assert.DoesNotContain(todos, d => Despachos.Filtrar(d, "inexistente"));
        // O termo é o do nome do arquivo: o nome da subpasta ("DESPACHO 01 - …") não conta.
        Assert.DoesNotContain(todos, d => Despachos.Filtrar(d, "DESPACHO 01"));
    }

    [Theory]
    [InlineData("2099/0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)/PROJETO/ARQ 01-03.pdf", true)]
    [InlineData("2099/0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)/PROJETO/script.cmd", false)]
    [InlineData("MODELOS/atalho.lnk", false)]
    [InlineData("2099/0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)/PROJETO", false)]
    [InlineData("2099/nao existe.pdf", false)]
    public void abrir_externo_so_documentos(string relativo, bool permitido)
    {
        var caminho = Path.Combine(Raiz, relativo.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(permitido, AbrirExterno.Permitido(caminho, out var motivo));
        Assert.Equal(permitido, motivo is null);
        if (relativo.EndsWith("script.cmd"))
            Assert.Equal("Este tipo de arquivo não é aberto pelo editor (.cmd). Use Mostrar no Explorador.", motivo);
    }

    [Fact]
    public void abrir_externo_lista_as_onze_extensoes()
    {
        Assert.Equal(new[] { ".doc", ".docx", ".dwg", ".dxf", ".jpeg", ".jpg", ".pdf", ".png", ".txt", ".xls", ".xlsx" },
            AbrirExterno.Extensoes.OrderBy(e => e, StringComparer.Ordinal));
    }

    [Fact]
    public void raiz_ausente_vira_aviso()
    {
        var r = Processos.Listar(Path.Combine(Raiz, "nao-existe"), CancellationToken.None);
        Assert.Empty(r.Itens);
        Assert.Contains("não foi encontrada", Assert.Single(r.Avisos));
    }

    [Fact]
    public void arvore_grande_e_lida_por_inteiro()
    {
        using var t = Ambiente.PastaDeTeste("pastas-grande");
        for (var i = 1; i <= 2000; i++)
            Directory.CreateDirectory(Path.Combine(t, (2000 + i % 20).ToString(), $"{i:D4} - {2000 + i % 20} - REQUERENTE {i} (FICTICIO)"));
        var sw = Stopwatch.StartNew();
        var r = Processos.Listar(t, CancellationToken.None);
        sw.Stop();
        Assert.Equal(2000, r.Itens.Count);
        Assert.Empty(r.Avisos);
        Console.WriteLine($"Listar 2000 processos: {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void cancelamento_interrompe_a_leitura()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => Processos.Listar(Raiz, cts.Token));
        Assert.Throws<OperationCanceledException>(() => Despachos.Listar(Array.Empty<Processo>(), cts.Token));
        Assert.Throws<OperationCanceledException>(() => Processos.Detalhar(Achar("0001"), cts.Token));
    }

    [Fact]
    public void abrir_externo_recusa_fluxo_alternativo_com_arquivo_base_existente()
    {
        using var t = Ambiente.PastaDeTeste("pastas-fluxo");
        var baseArq = Path.Combine(t, "x.pdf");
        File.WriteAllText(baseArq, "x");
        Assert.True(AbrirExterno.Permitido(baseArq, out _));
        Assert.False(AbrirExterno.Permitido(baseArq + ":fluxo", out var motivo));
        Assert.Contains("caracteres não permitidos", motivo);
    }

    [Fact]
    public void abrir_externo_recusa_dupla_extensao_e_pasta_com_nome_de_arquivo()
    {
        using var t = Ambiente.PastaDeTeste("pastas-dupla");
        foreach (var nome in new[] { "x.pdf.exe", "x.pdf.lnk" })
        {
            File.WriteAllText(Path.Combine(t, nome), "x");
            Assert.False(AbrirExterno.Permitido(Path.Combine(t, nome), out _));
        }
        var pasta = Path.Combine(t, "foo.pdf");
        Directory.CreateDirectory(pasta);
        Assert.False(AbrirExterno.Permitido(pasta, out var motivo));
        Assert.Contains("Pastas", motivo);
    }

    static void CriarJuncao(string juncao, string alvo)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{juncao}\" \"{alvo}\"") { CreateNoWindow = true, RedirectStandardOutput = true };
        using var proc = Process.Start(psi)!;
        proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        Assert.Equal(0, proc.ExitCode);
    }

    [Fact]
    public void juncao_e_ignorada_na_listagem_e_recusada_na_abertura_mas_pasta_comum_e_lida()
    {
        using var t = Ambiente.PastaDeTeste("pastas-juncao");
        CopiarArvore(Raiz, t);
        Assert.False(Processos.EhLink(Path.Combine(t, "2099")));

        var alvo = Path.Combine(t, "2099", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)");
        var juncao = Path.Combine(t, "2099", "0099 - 2099 - JUNCAO (FICTICIO)");
        CriarJuncao(juncao, alvo);
        Assert.True(Processos.EhLink(juncao));
        var itens = Processos.Listar(t, CancellationToken.None).Itens;
        Assert.DoesNotContain(itens, p => p.Numero == 99);
        Assert.Equal(4, itens.Count);

        var p1 = itens.Single(x => x.Numero == 1);
        CriarJuncao(Path.Combine(p1.Pasta, "DOCUMENTOS", "atalho"), Path.Combine(p1.Pasta, "PROJETO"));
        var d = Processos.Detalhar(p1, CancellationToken.None);
        Assert.Equal(new[] { "ART.pdf" }, d.Documentos.Select(a => Path.GetFileName(a.Relativo)));

        Assert.False(AbrirExterno.Permitido(juncao, out _));
        Assert.True(AbrirExterno.Permitido(Path.Combine(alvo, "PROJETO", "ARQ 01-03.pdf"), out _));
    }

    [Fact]
    public void atalho_simbolico_de_arquivo_e_recusado_quando_o_sistema_deixa_criar()
    {
        using var t = Ambiente.PastaDeTeste("pastas-simbolico");
        var alvo = Path.Combine(t, "real.pdf");
        File.WriteAllText(alvo, "x");
        var link = Path.Combine(t, "link.pdf");
        try { File.CreateSymbolicLink(link, alvo); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // sem privilégio para link simbólico
        Assert.False(AbrirExterno.Permitido(link, out var motivo));
        Assert.Contains("Links", motivo);
    }

    [Fact]
    public void data_invalida_de_despacho_vira_aviso()
    {
        using var t = Ambiente.PastaDeTeste("pastas-data");
        Directory.CreateDirectory(Path.Combine(t, "2099", "0005 - 2099 - TESTE (FICTICIO)", "DESPACHO 01 - 2099-02-31"));
        Directory.CreateDirectory(Path.Combine(t, "2099", "0005 - 2099 - TESTE (FICTICIO)", "DESPACHO 02 - 2099-02-28"));
        var p = Processos.Listar(t, CancellationToken.None).Itens.Single();
        var d = Processos.Detalhar(p, CancellationToken.None);
        Assert.Equal(new[] { 2 }, d.Despachos.Select(x => x.Numero));
        Assert.Contains("data", Assert.Single(d.Avisos));
    }

    [Fact]
    public void projeto_le_no_maximo_tres_niveis()
    {
        using var t = Ambiente.PastaDeTeste("pastas-niveis");
        var proc = Path.Combine(t, "2099", "0005 - 2099 - TESTE (FICTICIO)");
        foreach (var rel in new[] { "n1.pdf", "a/n2.pdf", "a/b/n3.pdf", "a/b/c/n4.pdf" })
        {
            var f = Path.Combine(proc, "PROJETO", rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "x");
        }
        var p = Processos.Listar(t, CancellationToken.None).Itens.Single();
        Assert.Equal(new[] { "n1.pdf", "n2.pdf", "n3.pdf" }, Processos.Detalhar(p, CancellationToken.None).Projeto.Select(a => Path.GetFileName(a.Relativo)).Order());
    }
}
