using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Criar processo (Tarefa 19, desenho §12.3): como o <c>criar</c> do pasta_processo.py do kit.</summary>
public class CriacaoProcessoTestes
{
    [Theory]
    [InlineData("15004", "15.004")]
    [InlineData("15.004", "015004")]
    [InlineData("1.234.567", "1234567")]
    public void Ponto_de_milhar_nao_cria_segunda_pasta(string primeiro, string segundo)
    {
        using var raiz = Ambiente.PastaDeTeste("proc-milhar");
        var (a, nova) = CriacaoProcesso.Criar(raiz, primeiro, 2099, "Exemplo");
        Assert.True(nova);
        var (b, outra) = CriacaoProcesso.Criar(raiz, segundo, 2099, "Outro");
        Assert.False(outra);
        Assert.Equal(a.Pasta, b.Pasta);
        Assert.Equal(primeiro, b.Identificador);
        Assert.Equal(ProtocoloProcesso.NumeroDe(segundo), b.Numero);
        Assert.Single(Processos.Listar(raiz, default).Itens);
    }

    [Fact]
    public async Task Criacoes_concorrentes_com_mesmo_protocolo_compartilham_a_pasta()
    {
        using var raiz = Ambiente.PastaDeTeste("proc-concorrente");
        var tarefas = Enumerable.Range(1, 6).Select(i => Task.Run(() =>
            CriacaoProcesso.Criar(raiz, i % 2 == 0 ? "15004" : "15.004", 2099, $"Exemplo {i}")));
        var resultados = await Task.WhenAll(tarefas);
        Assert.Single(resultados, r => r.Criado);
        Assert.Single(resultados.Select(r => r.Processo.Pasta).Distinct());
        Assert.Single(Processos.Listar(raiz, default).Itens);
        Assert.Empty(Directory.GetFiles(raiz));
    }

    [Theory]
    [InlineData("001AB", "001AB/2026")]
    [InlineData("../../001:A", "../../001:A/2026")]
    [InlineData("PROC123", "PROC123/2026")]
    [InlineData("PROCESSO123", "PROCESSO123/2026")]
    [InlineData("PROC-ALFA", "PROC-ALFA/2026")]
    [InlineData("PETIÇÃO_12", "PETIÇÃO_12/2026")]
    [InlineData("procc.123", "procc.123/2026")]
    [InlineData("FINALIZADO-123", "FINALIZADO-123/2026")]
    public void Identificador_reabre_e_identifica_a_prancha(string id, string protocolo)
    {
        using var t = Ambiente.PastaDeTeste("proc-identificador");
        var (p, _) = CriacaoProcesso.Criar(t, id, 2026, "Teste");
        var relido = Assert.Single(Processos.Listar(t, CancellationToken.None).Itens);
        Assert.Equal(protocolo, relido.Protocolo);
        Assert.True(Processos.Filtrar(relido, id));
        Assert.Equal(protocolo, PeticaoDaPrancha.Identificar(Path.Combine(p.Pasta, "DOCUMENTOS", "Folha.pdf")));
        Assert.Equal(p.Pasta, CriacaoProcesso.Criar(t, id, 2026, "Outro").Processo.Pasta);
    }

    [Fact]
    public async Task reabrir_a_trava_em_sequencia_e_em_paralelo_preserva_uma_unica_pasta()
    {
        using var t = Ambiente.PastaDeTeste("proc-trava");
        var pedidos = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            CriacaoProcesso.Criar(t, "AB/35", 2099, $"Exemplo {i}")));
        var resultados = await Task.WhenAll(pedidos);
        Assert.Single(resultados, r => r.Criado);
        var pasta = Assert.Single(resultados.Select(r => r.Processo.Pasta).Distinct());
        for (int i = 0; i < 12; i++)
        {
            var reaberto = CriacaoProcesso.Criar(t, "AB/35", 2099, $"Outro {i}");
            Assert.False(reaberto.Criado);
            Assert.Equal(pasta, reaberto.Processo.Pasta);
        }
        Assert.Single(Processos.Listar(t, CancellationToken.None).Itens);
    }

    [Fact]
    public void marcador_do_identificador_em_uso_nao_permite_duplicar_a_pasta()
    {
        using var t = Ambiente.PastaDeTeste("proc-marcador-em-uso");
        var original = CriacaoProcesso.Criar(t, "AB/33", 2099, "Exemplo").Processo;
        var marcador = Path.Combine(original.Pasta, CriacaoProcesso.ArquivoIdentificador);
        var folha = Path.Combine(original.Pasta, "DOCUMENTOS", "Folha.pdf");
        using (File.Open(marcador, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(PeticaoDaPrancha.Identificar(folha));
            Assert.Throws<IOException>(() => CriacaoProcesso.Criar(t, "AB/33", 2099, "Outro"));
        }
        Assert.Equal("AB/33/2099", PeticaoDaPrancha.Identificar(folha));

        Assert.Single(Processos.Listar(t, CancellationToken.None).Itens);
        var (processo, criado) = CriacaoProcesso.Criar(t, "AB/33", 2099, "Outro");
        Assert.False(criado);
        Assert.Equal(original.Pasta, processo.Pasta);
        Assert.Equal("AB/33/2099", processo.Protocolo);
    }

    [Fact]
    public void protocolo_com_prefixo_literal_nao_se_confunde_com_numero_e_reabre_o_marcador_antigo()
    {
        using var t = Ambiente.PastaDeTeste("proc-prefixo-literal");
        var (p, _) = CriacaoProcesso.Criar(t, "PROC123", 2026, "Teste");
        var marcador = Assert.Single(Directory.GetFiles(p.Pasta));
        Assert.Equal(".PMVNI-IDENTIFICADOR.TXT", Path.GetFileName(marcador));
        var temporario = Path.Combine(p.Pasta, "mudar-caixa.tmp");
        File.Move(marcador, temporario);
        File.Move(temporario, Path.Combine(p.Pasta, ".pmvni-identificador.txt"));

        Assert.Equal("PROC123/2026", Processos.DaPasta(p.Pasta).Protocolo);
        Assert.True(CriacaoProcesso.Criar(t, 123, 2026, "Teste").Criado);
        Assert.Equal(p.Pasta, Assert.Single(CriacaoProcesso.Localizar(t, "PROC123", 2026)).Pasta);
    }

    [Fact]
    public void criar_processo_como_o_kit()
    {
        using var t = Ambiente.PastaDeTeste("proc-criar");
        var (p, criado) = CriacaoProcesso.Criar(t, 9998, 2099, "Fulána  de Tál");
        Assert.True(criado);
        Assert.Equal(Path.Combine(t, "2099", "9998 - 2099 - FULANA DE TAL"), p.Pasta);
        Assert.Equal((9998, 2099, "FULANA DE TAL"), (p.Numero, p.Ano, p.Requerente));
        Assert.True(Directory.Exists(Path.Combine(p.Pasta, "DOCUMENTOS")));
        Assert.True(Directory.Exists(Path.Combine(p.Pasta, "PROJETO", "INICIAL")));

        var (de_novo, criadoDeNovo) = CriacaoProcesso.Criar(t, 9998, 2099, "Outro Nome");
        Assert.False(criadoDeNovo);
        Assert.Equal(p.Pasta, de_novo.Pasta);
        Assert.Single(Directory.GetDirectories(Path.Combine(t, "2099")));
    }

    [Fact]
    public void criar_processo_reutiliza_nome_fora_do_padrao()
    {
        using var t = Ambiente.PastaDeTeste("proc-reuso");
        var existente = Path.Combine(t, "2099", "9997-2099 - X");
        Directory.CreateDirectory(existente);
        var (p, criado) = CriacaoProcesso.Criar(t, 9997, 2099, "Fulano");
        Assert.False(criado);
        Assert.Equal(existente, p.Pasta);
        Assert.Equal(new[] { existente }, Directory.GetDirectories(Path.Combine(t, "2099")));
        Assert.Empty(Directory.GetFileSystemEntries(existente));

        // "FINALIZADO - ..." e zeros à esquerda também são o mesmo processo.
        var finalizado = Path.Combine(t, "2098", "FINALIZADO - 0123 - 2098 - Z");
        Directory.CreateDirectory(finalizado);
        var (f, criadoF) = CriacaoProcesso.Criar(t, 123, 2098, "Fulano");
        Assert.False(criadoF);
        Assert.Equal(finalizado, f.Pasta);
        Assert.Equal(new[] { "2098", "2099" }, Directory.GetDirectories(t).Select(Path.GetFileName).OrderBy(x => x).ToArray());
    }

    [Theory]
    [InlineData("Fulána  de Tál", "FULANA DE TAL")]
    [InlineData("  joão  d'ávila & filhos ", "JOAO D'AVILA & FILHOS")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "A B C D E F G H I J")]
    [InlineData("nome.", "NOME")]
    public void nome_do_requerente_como_o_kit(string entrada, string esperado) => Assert.Equal(esperado, CriacaoProcesso.NomeRequerente(entrada));

    [Fact]
    public void nome_do_requerente_limitado_a_80()
    {
        var longo = new string('A', 79) + " " + new string('B', 20);
        var r = CriacaoProcesso.NomeRequerente(longo);
        Assert.Equal(new string('A', 79), CriacaoProcesso.NomeRequerente(new string('A', 79) + ".B"));
        Assert.Equal(new string('A', 79), CriacaoProcesso.NomeRequerente(new string('A', 79) + "🏠"));
        Assert.Throws<ArgumentException>(() => CriacaoProcesso.NomeRequerente(". ."));
        Assert.Equal(79, r.Length);   // o corte cai no espaço e o espaço final sai
    }

    [Fact]
    public void pasta_do_ano_que_e_atalho_nao_recebe_processo_novo()
    {
        using var t = Ambiente.PastaDeTeste("proc-juncao");
        var fora = Path.Combine(t, "fora"); Directory.CreateDirectory(fora);
        var raiz = Path.Combine(t, "raiz"); Directory.CreateDirectory(raiz);
        if (!ArquivamentoTestes.CriarJuncao(Path.Combine(raiz, "2099"), fora)) return;    // sem permissão para atalhos neste PC: nada a provar
        var e = Assert.Throws<IOException>(() => CriacaoProcesso.Criar(raiz, 5, 2099, "Fulano"));
        Assert.Equal("A pasta 2099 é um atalho (link); o editor não cria processos nela.", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(fora));
    }

    [Fact]
    public void dados_invalidos_sao_recusados()
    {
        using var t = Ambiente.PastaDeTeste("proc-invalido");
        Assert.Throws<ArgumentException>(() => CriacaoProcesso.Criar(t, 1, 2099, "  ..  "));
        Assert.Throws<ArgumentException>(() => CriacaoProcesso.Criar(t, 0, 2099, "X"));
        Assert.Throws<ArgumentException>(() => CriacaoProcesso.Criar(t, 1, 1850, "X"));
        Assert.Throws<DirectoryNotFoundException>(() => CriacaoProcesso.Criar(Path.Combine(t, "nao-existe"), 1, 2099, "X"));
        Assert.Empty(Directory.GetFileSystemEntries(t));
    }
}
