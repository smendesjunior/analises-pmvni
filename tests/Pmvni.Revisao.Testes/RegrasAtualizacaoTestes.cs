using System.Security.Cryptography;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class RegrasAtualizacaoTestes : IDisposable
{
    [Fact]
    public void NotasDestacamSomenteOsParesDeAsteriscosDaMesmaLinha()
    {
        var partes = NotasAtualizacao.Trechos("**Meus processos** mostra os **resultados**.").ToArray();
        Assert.Equal([("Meus processos", true), (" mostra os ", false), ("resultados", true), (".", false)], partes);
        Assert.Equal([("Sem **fechamento", false)], NotasAtualizacao.Trechos("Sem **fechamento").ToArray());
        Assert.Equal([("<b>Texto</b> & 2 * 3", false)], NotasAtualizacao.Trechos("<b>Texto</b> & 2 * 3").ToArray());
        Assert.Equal([("****", false)], NotasAtualizacao.Trechos("****").ToArray());
        Assert.Equal(["Meus processos", "**Acompanhar**", "Texto"],
            NotasAtualizacao.Linhas("- Meus processos\r\n* **Acompanhar**\n\nTexto").ToArray());
    }

    readonly string pasta = Path.Combine(Path.GetTempPath(), "pmvni-atualizacao-" + Guid.NewGuid().ToString("N"));

    public RegrasAtualizacaoTestes() => Directory.CreateDirectory(pasta);

    public void Dispose() { try { Directory.Delete(pasta, true); } catch (IOException) { } }

    const string Atual = "20261115120000";

    static string Url(string tag = "build-20261116000000") => RegrasAtualizacao.PrefixoDownload + tag + "/" + RegrasAtualizacao.NomeExecutavelPublicado;

    (string Arquivo, ManifestoAtualizacao Manifesto) Executavel(string nome, int tamanho = 2_000_000, string compilacao = "20261116000000", byte enchimento = 7)
    {
        var bytes = Enumerable.Repeat(enchimento, tamanho).ToArray();
        bytes[0] = 0x4D; bytes[1] = 0x5A;
        var arquivo = Path.Combine(pasta, nome);
        File.WriteAllBytes(arquivo, bytes);
        return (arquivo, new ManifestoAtualizacao("0.1.0", compilacao, Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length, Url(), "Notas"));
    }

    [Fact]
    public async Task segunda_janela_antiga_nao_regride_entrega_ja_aplicada()
    {
        var (atual, _) = Executavel("Editor.exe", enchimento: 1);
        var (primeiro, novo) = Executavel("novo.bin", compilacao: "20261117000000", enchimento: 3);
        var (segundo, anterior) = Executavel("anterior.bin", enchimento: 2);
        var kit = new ComponentesDaEntrega("1.0", "1.0");
        novo = novo with { Url = Url("build-" + novo.Compilacao), Componentes = kit };
        await RegrasAtualizacao.AplicarEntregaAsync(novo, Atual, "0.1", atual, primeiro, _ => Task.CompletedTask, _ => Assert.Fail());
        await Assert.ThrowsAsync<InvalidDataException>(() => RegrasAtualizacao.AplicarEntregaAsync(
            anterior with { Componentes = kit }, Atual, "0.1", atual, segundo, _ => Task.CompletedTask, _ => Assert.Fail()));
        RegrasAtualizacao.Conferir(atual, novo);
    }

    [Fact]
    public void Le_o_manifesto_e_recusa_o_que_nao_e_manifesto()
    {
        var m = RegrasAtualizacao.Ler("﻿{\"Version\":\"0.1.0\",\"Build\":\"20261116000000\",\"Sha256\":\"ab\",\"Size\":123,\"Url\":\"u\",\"Notes\":\"n\"}");
        Assert.Equal(new ManifestoAtualizacao("0.1.0", "20261116000000", "ab", 123, "u", "n"), m);
        Assert.Null(RegrasAtualizacao.Ler("<html>404</html>"));
        Assert.Null(RegrasAtualizacao.Ler("{\"Build\":\"1\",\"Sha256\":\"x\",\"Size\":\"grande\"}"));
        Assert.Null(RegrasAtualizacao.Ler("[]"));
        Assert.Null(RegrasAtualizacao.Ler(null));
        var hash = new string('a', 64);
        var conjunto = System.Text.Json.JsonSerializer.Serialize(new { Build = Atual, Sha256 = hash, Size = 123,
            Components = new { ChatGpt = "1.1.14", Claude = "1.0.11", CorreioSha256 = hash } });
        Assert.Equal(new ComponentesDaEntrega("1.1.14", "1.0.11"), RegrasAtualizacao.Ler(conjunto)?.Componentes);
        Assert.Null(RegrasAtualizacao.Ler(conjunto.Replace(Atual, "invalido")));
        Assert.Null(RegrasAtualizacao.Ler(conjunto.Replace(Atual, "2026111512000x")));
        Assert.Null(RegrasAtualizacao.Ler(conjunto.Replace(Atual, "2026111512000")));
        Assert.Null(RegrasAtualizacao.Ler(conjunto.Replace("1.0.11", "")));
        var tres = System.Text.Json.JsonSerializer.Serialize(new { Build = Atual, Sha256 = hash, Size = 123,
            Plugins = new { ChatGpt = "1.1.24", Claude = "1.0.21", Antigravity = "1.0.3" } });
        Assert.Equal("1.0.3", RegrasAtualizacao.Ler(tres)?.Componentes?.Antigravity);
        Assert.Null(RegrasAtualizacao.Ler(tres.Replace("1.0.3", "invalida")));
    }

    [Fact]
    public void So_aceita_compilacao_mais_nova_do_proprio_repositorio()
    {
        var bom = new ManifestoAtualizacao("0.1.0", "20261116000000", new string('a', 64), 90_000_000, Url(), null);
        Assert.True(RegrasAtualizacao.Aceitavel(bom, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Compilacao = Atual }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Compilacao = "20261101000000" }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Compilacao = "2026111600000x" }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Url = "https://github.com/outro/repo/releases/download/x/a.exe" }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Url = RegrasAtualizacao.PrefixoDownload + "../../x.exe" }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Url = null }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Sha256 = "zz" }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Tamanho = 0 }, Atual));
    }

    [Fact]
    public void Endereco_e_carimbo_precisam_corresponder_a_mesma_entrega()
    {
        var bom = new ManifestoAtualizacao("8.0.0", "20261116000000", new string('b', 64), 95_000_000, Url(), null);
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Url = Url("build-20261116000001") }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Url = Url().Replace("PMVNI.exe", "PMVNI2.exe") }, Atual));
        Assert.False(RegrasAtualizacao.Aceitavel(bom with { Compilacao = "20261131000000", Url = Url("build-20261131000000") }, Atual));
        Assert.False(RegrasAtualizacao.CompilacaoValida("20270229010000"));
        Assert.True(RegrasAtualizacao.CompilacaoValida("20280229010000"));
    }

    [Fact]
    public void A_limpeza_so_remove_arquivos_gerados_pelo_atualizador_e_respeita_a_troca_em_curso()
    {
        string Criar(string nome, int idadeEmDias)
        {
            var caminho = Path.Combine(pasta, nome);
            File.WriteAllText(caminho, nome);
            File.SetLastWriteTimeUtc(caminho, DateTime.UtcNow.AddDays(-idadeEmDias));
            return caminho;
        }
        var id = Guid.NewGuid().ToString("N");
        var copia = Criar("antigo-usuario.exe.old", 10);
        var outro = Criar("novo-relatorio.exe.tmp", 10);
        var ativo = Criar($"novo-{id}.exe.tmp", 0);
        var novo = Criar($"novo-{Guid.NewGuid():N}.exe.tmp", 2);
        var antigo = Criar($"antigo-{Guid.NewGuid():N}.exe.old", 2);
        var parcial = Criar($"{RegrasAtualizacao.NomeExecutavelPublicado}.{id}.part", 2);
        var outroDownload = Criar($"{RegrasAtualizacao.NomeExecutavelPublicado}.{Guid.NewGuid():N}.part", 0);
        Assert.Equal(2, RegrasAtualizacao.LimparAntigos(pasta));
        Assert.True(File.Exists(parcial));
        Assert.Equal(1, RegrasAtualizacao.LimparDownloads(pasta));
        Assert.True(File.Exists(outroDownload));
        Assert.False(File.Exists(parcial));
        Assert.True(File.Exists(copia) && File.Exists(outro) && File.Exists(ativo));
        Assert.False(File.Exists(novo) || File.Exists(antigo));
    }

    [Fact]
    public void Arquivo_bloqueado_impede_a_troca_sem_perder_o_executavel()
    {
        var (atual, anterior) = Executavel("Editor.exe", enchimento: 1);
        var (novo, m) = Executavel("baixado.exe", enchimento: 2);
        using (File.Open(atual, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => RegrasAtualizacao.TrocarExecutavel(atual, novo, m));
        RegrasAtualizacao.Conferir(atual, anterior);
        Assert.Equal(2, Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void Confere_tamanho_hash_e_cabecalho()
    {
        var (arquivo, m) = Executavel("novo.exe");
        RegrasAtualizacao.Conferir(arquivo, m);
        Assert.True(RegrasAtualizacao.PodeReaproveitar(arquivo, m));
        Assert.Throws<InvalidDataException>(() => RegrasAtualizacao.Conferir(arquivo, m with { Tamanho = m.Tamanho + 1 }));
        Assert.Throws<InvalidDataException>(() => RegrasAtualizacao.Conferir(arquivo, m with { Sha256 = new string('0', 64) }));
        Assert.False(RegrasAtualizacao.PodeReaproveitar(Path.Combine(pasta, "nao-existe.exe"), m));
    }

    [Fact]
    public async Task Correio_ocupado_nao_impede_a_troca_do_Editor_nem_pede_para_fechar_o_programa()
    {
        var (atual, _) = Executavel("Editor.exe", enchimento: 1);
        var (novo, m) = Executavel("baixado.exe", enchimento: 2);
        var componentes = new ComponentesDaEntrega("1.0", "1.0");
        m = m with { Componentes = componentes };
        var ocupado = new IOException("Feche o Correio e o Editor paralelo antes de atualizar ou reverter.");
        var erros = new List<Exception>();
        Task KitOcupado(ComponentesDaEntrega _) => Task.FromException(ocupado);
        using (File.Open(atual, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            var resultado = await RegrasAtualizacao.AplicarEntregaAsync(m, Atual, "0.0.9", atual, novo, KitOcupado, erros.Add);
            Assert.Equal(EtapaAtualizacao.Pronta, resultado.Etapa);
            Assert.Contains("pendente", resultado.Texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Feche o Correio", resultado.Texto);
            Assert.Equal(m.Notas, resultado.Notas);
            RegrasAtualizacao.Conferir(atual, m);
        }
        // A nova abertura repete apenas a sincronização. Dispensa o arquivo baixado.
        File.Delete(novo);
        var pendente = await RegrasAtualizacao.AplicarEntregaAsync(m, m.Compilacao, "0.1", atual, novo, KitOcupado, erros.Add);
        Assert.Equal(EtapaAtualizacao.ComponentesPendentes, pendente.Etapa);
        Assert.DoesNotContain("executável", pendente.Texto);
        Assert.Equal(new[] { ocupado, ocupado }, erros);
        var emDia = await RegrasAtualizacao.AplicarEntregaAsync(m, m.Compilacao, "0.1", atual, novo, _ => Task.CompletedTask, erros.Add);
        Assert.Equal(EtapaAtualizacao.EmDia, emDia.Etapa);
    }

    [Fact]
    public async Task falha_real_de_integridade_impede_a_troca_e_preserva_o_Editor()
    {
        var (atual, antigo) = Executavel("Editor.exe", enchimento: 1);
        var (novo, m) = Executavel("baixado.exe", enchimento: 2);
        m = m with { Componentes = new("1.0", "1.0"), Sha256 = new string('0', 64) };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            RegrasAtualizacao.AplicarEntregaAsync(m, Atual, "0.0.9", atual, novo, _ => Task.CompletedTask, _ => Assert.Fail()));
        RegrasAtualizacao.Conferir(atual, antigo);
    }

    [Fact]
    public void Troca_o_executavel_e_guarda_o_antigo_para_apagar_depois()
    {
        var (atual, _) = Executavel("Editor.exe", enchimento: 1);
        var (novo, m) = Executavel("baixado.exe", enchimento: 2);
        using (File.Open(atual, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) // como o .exe em uso
            RegrasAtualizacao.TrocarExecutavel(atual, novo, m);
        Assert.Equal(File.ReadAllBytes(novo), File.ReadAllBytes(atual));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
        RegrasAtualizacao.LimparAntigos(pasta);
        Assert.Empty(Directory.GetFiles(pasta, RegrasAtualizacao.PrefixoAntigo + "*"));
    }

    [Fact]
    public void Troca_recusada_deixa_o_executavel_como_estava()
    {
        var (atual, _) = Executavel("Editor.exe", enchimento: 1);
        var antes = File.ReadAllBytes(atual);
        var (novo, m) = Executavel("baixado.exe", enchimento: 2);
        Assert.Throws<InvalidDataException>(() => RegrasAtualizacao.TrocarExecutavel(atual, novo, m with { Sha256 = new string('0', 64) }));
        Assert.Equal(antes, File.ReadAllBytes(atual));
        Assert.Equal(2, Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void Texto_da_versao_e_intervalos()
    {
        Assert.Equal("1.0 · compilação 20261116021306", RegrasAtualizacao.TextoVersao("1.0.0", "20261116021306"));
        Assert.Equal("0.6.8 · compilação de desenvolvimento", RegrasAtualizacao.TextoVersao("0.6.8", null));
        // 1.0.0: a versão exibida ao usuário omite a parte final zerada; a técnica não muda.
        Assert.Equal("1.0", RegrasAtualizacao.VersaoExibida("1.0.0"));
        Assert.Equal("1.0", RegrasAtualizacao.VersaoExibida("1.0.0.0"));
        Assert.Equal("1.2.3", RegrasAtualizacao.VersaoExibida("1.2.3"));
        Assert.Equal("1.1", RegrasAtualizacao.VersaoExibida("1.1.0"));
        Assert.Equal("2.0.0", RegrasAtualizacao.VersaoExibida("2.0.0.0"));
        Assert.Equal("2.0", RegrasAtualizacao.VersaoExibida("2.0"));
        Assert.Equal("", RegrasAtualizacao.VersaoExibida(null));
        Assert.Equal("dev", RegrasAtualizacao.VersaoExibida("dev"));
        Assert.Equal(TimeSpan.FromMinutes(15), RegrasAtualizacao.ProximaConsulta(2));
        Assert.Equal(TimeSpan.FromHours(6), RegrasAtualizacao.ProximaConsulta(3));
        Assert.StartsWith("https://github.com/smendesjunior/analises-pmvni/releases/latest/download/", RegrasAtualizacao.UrlManifesto);
    }

    [Fact]
    public async Task Transicao_8_para_9_prefere_Plugins_e_mantem_o_Editor_quando_o_kit_esta_indisponivel()
    {
        const string anterior = "20261225145959", nova = "20261226120000";
        var (instalado, _) = Executavel("Editor-8711.exe", compilacao: anterior, enchimento: 8);
        var (baixado, arquivo) = Executavel("EditorRelatoriosPMVNI.exe", compilacao: nova, enchimento: 9);
        var plugins = new ComponentesDaEntrega("1.1.30", "1.0.27", "1.0.9");
        var legado = new { plugins.ChatGpt, plugins.Claude, plugins.Antigravity, CorreioSha256 = arquivo.Sha256 };
        string Ficha(ComponentesDaEntrega atuais, object? compatibilidade) =>
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Version = "9.0.0", Build = nova, arquivo.Sha256, Size = arquivo.Tamanho, Url = Url("build-" + nova),
                Plugins = atuais, Components = compatibilidade
            });
        var m = Assert.IsType<ManifestoAtualizacao>(RegrasAtualizacao.Ler(Ficha(plugins, legado)));
        Assert.Equal(plugins, m.Componentes);
        Assert.Equal("9.0.0", RegrasAtualizacao.VersaoExibida(m.Versao));
        Assert.True(RegrasAtualizacao.Aceitavel(m, anterior));
        var erros = new List<Exception>();
        var pronto = await RegrasAtualizacao.AplicarEntregaAsync(m, anterior, "8.7.11", instalado, baixado,
            _ => throw new IOException("Kit indisponível no ensaio."), erros.Add);
        Assert.Equal(EtapaAtualizacao.Pronta, pronto.Etapa);
        Assert.IsType<IOException>(Assert.Single(erros));
        RegrasAtualizacao.Conferir(instalado, m);
        var confirmado = await RegrasAtualizacao.AplicarEntregaAsync(m, nova, "9.0.0", instalado, baixado,
            versoes => { Assert.Equal(plugins, versoes); return Task.CompletedTask; }, _ => Assert.Fail());
        Assert.Equal(EtapaAtualizacao.EmDia, confirmado.Etapa);
        // Um campo do contrato anterior não pode exigir complementos, nem mascarar um erro em Plugins.
        Assert.Equal(plugins, RegrasAtualizacao.Ler(Ficha(plugins, null))?.Componentes);
        Assert.Null(RegrasAtualizacao.Ler(Ficha(plugins with { ChatGpt = "invalido" }, legado)));
    }

    [Fact]
    public async Task Oferta_atualizacao_8_3_0_para_editor_8_2_0_e_reconhece_em_dia_na_compilacao_atual()
    {
        const string compilacao820 = "20261222020707";
        const string compilacao830 = "20261222154126";
        var (atual820, _) = Executavel("Editor-820.exe", enchimento: 4, compilacao: compilacao820);
        var (baixado830, base830) = Executavel("EditorRelatoriosPMVNI.exe", enchimento: 8, compilacao: compilacao830);
        var jsonPublico = System.Text.Json.JsonSerializer.Serialize(new
        {
            Version = "8.3.0",
            Build = compilacao830,
            Sha256 = base830.Sha256,
            Size = base830.Tamanho,
            Url = Url("build-" + compilacao830),
            Notes = "Editor 8.3.0 validado sem chamadas de análise.",
            Components = new
            {
                ChatGpt = "1.1.30",
                Claude = "1.0.27",
                Antigravity = "1.0.9",
                CorreioSha256 = new string('c', 64)
            }
        });

        var manifesto = RegrasAtualizacao.Ler(jsonPublico);
        Assert.NotNull(manifesto);
        Assert.True(RegrasAtualizacao.MaisNova(manifesto!, compilacao820));
        Assert.True(RegrasAtualizacao.Aceitavel(manifesto!, compilacao820));
        Assert.Equal("1.1.30", manifesto!.Componentes!.ChatGpt);
        Assert.Equal("1.0.27", manifesto.Componentes.Claude);
        Assert.Equal("1.0.9", manifesto.Componentes.Antigravity);

        ComponentesDaEntrega? sincronizados = null;
        EstadoAtualizacao pronto;
        using (File.Open(atual820, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            pronto = await RegrasAtualizacao.AplicarEntregaAsync(
                manifesto, compilacao820, "8.2", atual820, baixado830,
                c => { sincronizados = c; return Task.CompletedTask; },
                _ => Assert.Fail("Não deveria registrar erro na sincronização limpa."));
        }
        Assert.Equal(EtapaAtualizacao.Pronta, pronto.Etapa);
        Assert.Equal(manifesto.Componentes, sincronizados);
        RegrasAtualizacao.Conferir(atual820, manifesto);

        Assert.False(RegrasAtualizacao.MaisNova(manifesto, compilacao830));
        var emDia = await RegrasAtualizacao.AplicarEntregaAsync(
            manifesto, compilacao830, "8.3", atual820, baixado830,
            _ => Task.CompletedTask, _ => Assert.Fail());
        Assert.Equal(EtapaAtualizacao.EmDia, emDia.Etapa);
    }
}
