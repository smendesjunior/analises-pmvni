using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Pmvni.App;

internal enum EtapaAtualizacao { Verificando, EmDia, Baixando, Pronta, ComponentesPendentes, Falhou, Desligada }

internal sealed record EstadoAtualizacao(EtapaAtualizacao Etapa, string Texto, string? Notas = null);

/// <summary>Manifesto publicado na Release do GitHub junto do executável (<see cref="RegrasAtualizacao.NomeManifesto"/>).</summary>
/// <param name="Notas">O que mudou nesta versão (texto simples, uma linha por item); opcional.</param>
public sealed record ManifestoAtualizacao(string? Versao, string Compilacao, string Sha256, long Tamanho, string? Url, string? Notas)
{
    public ComponentesDaEntrega? Componentes { get; init; }
}

public sealed record ComponentesDaEntrega(string ChatGpt, string Claude, string? Antigravity = null);

/// <summary>
/// Regras da atualização automática do editor (no padrão do <c>UpdateRules</c> do WinStatusBar): onde procurar, o que aceitar, como conferir
/// o download e como trocar o executável. O editor é um executável único e portátil (sem instalador): a versão nova é baixada, conferida
/// (tamanho e SHA-256) e trocada no lugar do .exe em uso, que é só renomeado (o Windows deixa renomear um .exe aberto) e apagado na
/// próxima abertura. Vale ao abrir o editor de novo. Sem tipos WinUI: compilado também nos testes.
/// </summary>
public static class RegrasAtualizacao
{
    public const string Repositorio = "smendesjunior/analises-pmvni";
    public const string NomeManifesto = "EditorRelatoriosPMVNI-update.json";
    public const string NomeExecutavelPublicado = "EditorRelatoriosPMVNI.exe";

    internal static async Task<EstadoAtualizacao> AplicarEntregaAsync(ManifestoAtualizacao m,
        string compilacaoAtual, string versaoAtual, string exeAtual, string baixado,
        Func<ComponentesDaEntrega, Task>? sincronizar, Action<Exception> registrarPendencia)
    {
        var componentes = m.Componentes ?? throw new InvalidDataException("A publicação não informa as versões dos componentes.");
        var nova = m.Compilacao != compilacaoAtual;
        if (nova && !Aceitavel(m, compilacaoAtual))
            throw new InvalidDataException("A versão encontrada não passou na conferência de segurança e foi ignorada.");
        // A troca confere o arquivo e restaura a cópia anterior se falhar. Um erro
        // do kit não pode impedir a instalação do próprio Editor que o corrige.
        if (nova) InstalarSeMaisNova(exeAtual, baixado, m);
        bool pendente = false;
        try
        {
            if (sincronizar is null) throw new InvalidOperationException("A atualização dos componentes ainda não está disponível.");
            await sincronizar(componentes);
        }
        catch (Exception e)
        {
            registrarPendencia(e);
            pendente = true;
        }
        if (!nova) return pendente
            ? new(EtapaAtualizacao.ComponentesPendentes, $"Editor {versaoAtual} em dia. Há uma atualização pendente em Ajustes › Kit PMVNI.", m.Notas)
            : new(EtapaAtualizacao.EmDia, $"Editor {versaoAtual}, plugins e e-mail em dia.", m.Notas);
        var rotulo = m.Versao is { } mv ? VersaoExibida(mv) : m.Compilacao;
        var aviso = pendente ? " Há uma atualização pendente em Ajustes › Kit PMVNI." : "";
        return new(EtapaAtualizacao.Pronta, $"Editor {rotulo} instalado. Clique em Reiniciar agora para usar a nova versão." + aviso, m.Notas);
    }

    /// <summary>Link fixo da Release mais recente (sem token e sem o limite de consultas da API do GitHub).</summary>
    public const string UrlManifesto = "https://github.com/" + Repositorio + "/releases/latest/download/" + NomeManifesto;

    // O carimbo do processo em memória pode ser anterior ao do destino. Leia o
    // arquivo instalado dentro da mesma trava que protege a substituição.
    static void InstalarSeMaisNova(string destino, string baixado, ManifestoAtualizacao m)
    {
        var caminho = Path.GetFullPath(destino);
        var chave = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(caminho.ToUpperInvariant()));
        using var mutex = new Mutex(false, "PMVNI-Atualizar-" + Convert.ToHexString(chave));
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(15)))
                throw new IOException("Outra janela está atualizando o Editor. Tente novamente.");
        }
        catch (AbandonedMutexException) { }
        try
        {
            static string? Carimbo(string arquivo)
            {
                var versao = System.Diagnostics.FileVersionInfo.GetVersionInfo(arquivo).ProductVersion;
                var partes = versao?.Split("+build.", 2, StringSplitOptions.None);
                return partes is [_, var sufixo] && sufixo.Length >= 14 && CompilacaoValida(sufixo[..14])
                    ? sufixo[..14] : null;
            }
            string recibo = caminho + ".entrega";
            var instalada = Carimbo(caminho);
            if (instalada is null && File.Exists(recibo) && File.ReadAllLines(recibo) is [var data, var hash] &&
                CompilacaoValida(data))
            {
                using var f = File.OpenRead(caminho);
                if (Convert.ToHexString(SHA256.HashData(f)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    instalada = data;
            }
            if (instalada == m.Compilacao && PodeReaproveitar(caminho, m)) return;
            if (instalada != null && !MaisNova(m, instalada))
                throw new InvalidDataException("Outra janela já instalou esta compilação ou uma mais recente. Reinicie o Editor.");
            var recebida = Carimbo(baixado);
            if (recebida != null && recebida != m.Compilacao)
                throw new InvalidDataException("A compilação do arquivo difere da publicação.");
            TrocarExecutavel(caminho, baixado, m);
            // Entregas antigas sem carimbo legível pelo Windows. Só confiar no
            // recibo se o hash ainda corresponder ao executável encontrado.
            if (recebida is null) File.WriteAllLines(recibo, [m.Compilacao, m.Sha256]);
        }
        finally { mutex.ReleaseMutex(); }
    }

    /// <summary>Só executáveis das Releases deste repositório são aceitos.</summary>
    public const string PrefixoDownload = "https://github.com/" + Repositorio + "/releases/download/";

    /// <summary>Prefixo dos executáveis antigos renomeados durante a troca (apagados na próxima abertura).</summary>
    public const string PrefixoAntigo = "antigo-";
    public const string SufixoAntigo = ".exe.old";

    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(15);

    /// <summary>Espera da consulta automática: 15 min; depois de 3 falhas seguidas, 6 h.</summary>
    public static TimeSpan ProximaConsulta(int falhasSeguidas) => falhasSeguidas >= 3 ? TimeSpan.FromHours(6) : Intervalo;

    /// <summary>Carimbo de compilação válido: 14 dígitos (aaaaMMddHHmmss).</summary>
    public static bool CompilacaoValida(string? c) => c is { Length: 14 } && c.All(char.IsAsciiDigit) &&
        DateTime.TryParseExact(c, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>Lê o manifesto; null se não for um manifesto (HTML de erro, JSON quebrado, campos com tipo errado).</summary>
    public static ManifestoAtualizacao? Ler(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('﻿'));
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            string? build = Texto(r, "Build"), sha = Texto(r, "Sha256");
            if (build is null || !CompilacaoValida(build) || sha is null || !r.TryGetProperty("Size", out var size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out var tamanho)) return null;
            ComponentesDaEntrega? componentes = null;
            // A partir de 9, Plugins é a fonte das versões. O fallback atende publicações antigas
            // sem converter metadados acessórios em pré-requisitos do Editor atual.
            if (r.TryGetProperty("Plugins", out var c) || r.TryGetProperty("Components", out c))
            {
                if (Texto(c, "ChatGpt") is not { } g || !Version.TryParse(g, out _) ||
                    Texto(c, "Claude") is not { } a || !Version.TryParse(a, out _)) return null;
                var antigravity = Texto(c, "Antigravity");
                if (c.TryGetProperty("Antigravity", out _) && !Version.TryParse(antigravity, out _)) return null;
                componentes = new(g, a, antigravity);
            }
            return new ManifestoAtualizacao(Texto(r, "Version"), build, sha, tamanho, Texto(r, "Url"), Texto(r, "Notes")) { Componentes = componentes };
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException) { return null; }
    }

    static string? Texto(JsonElement r, string nome) =>
        r.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A publicação é mais nova que esta compilação.</summary>
    public static bool MaisNova(ManifestoAtualizacao m, string compilacaoAtual) =>
        CompilacaoValida(m.Compilacao) && string.CompareOrdinal(m.Compilacao, compilacaoAtual) > 0;

    /// <summary>Mais nova, tamanho e hash bem formados e executável das Releases deste repositório.</summary>
    public static bool Aceitavel(ManifestoAtualizacao m, string compilacaoAtual) =>
        MaisNova(m, compilacaoAtual)
        && m.Tamanho is > 1_000_000 and < 2_000_000_000
        && m.Sha256 is { Length: 64 } && m.Sha256.All(char.IsAsciiHexDigit)
        && m.Url == $"{PrefixoDownload}build-{m.Compilacao}/{NomeExecutavelPublicado}";

    /// <summary>Confere tamanho, SHA-256 e cabeçalho de executável (MZ) do arquivo baixado antes de qualquer troca.</summary>
    public static void Conferir(string arquivo, ManifestoAtualizacao m)
    {
        if (new FileInfo(arquivo).Length != m.Tamanho)
            throw new InvalidDataException("O download veio incompleto; a atualização fica para a próxima consulta.");
        using var f = File.OpenRead(arquivo);
        var cabecalho = new byte[2];
        if (f.Read(cabecalho, 0, 2) != 2 || cabecalho[0] != 0x4D || cabecalho[1] != 0x5A)
            throw new InvalidDataException("O arquivo baixado não é um executável; a atualização foi ignorada.");
        f.Position = 0;
        if (!Convert.ToHexString(SHA256.HashData(f)).Equals(m.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A cópia baixada não confere com a publicação; a atualização fica para a próxima consulta.");
    }

    /// <summary>Download de uma tentativa anterior que ainda confere: dispensa baixar de novo.</summary>
    public static bool PodeReaproveitar(string arquivo, ManifestoAtualizacao m)
    {
        if (!File.Exists(arquivo)) return false;
        try { Conferir(arquivo, m); return true; }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Prepara e confere a nova cópia na pasta do programa. A substituição mantém uma cópia de segurança
    /// e dispensa o intervalo entre dois renomes em que o atalho ficava sem destino.
    /// </summary>
    public static void TrocarExecutavel(string exeAtual, string exeNovo, ManifestoAtualizacao m)
    {
        var pasta = Path.GetDirectoryName(exeAtual) ?? throw new InvalidOperationException("Pasta do executável desconhecida.");
        var temporario = Path.Combine(pasta, "novo-" + Guid.NewGuid().ToString("N") + ".exe.tmp");
        var antigo = Path.Combine(pasta, PrefixoAntigo + Guid.NewGuid().ToString("N") + SufixoAntigo);
        var criou = false;
        try
        {
            using (var origem = File.OpenRead(exeNovo))
            using (var destino = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                criou = true;
                origem.CopyTo(destino);
                destino.Flush(flushToDisk: true);
            }
            Conferir(temporario, m);
            try { File.Replace(temporario, exeAtual, antigo, ignoreMetadataErrors: true); }
            catch (Exception e) when (e is PlatformNotSupportedException ||
                e is IOException { HResult: unchecked((int)0x80070032) or unchecked((int)0x80070001) })
            {
                // Volumes sem suporte a ReplaceFile. Não retire a versão em uso antes da troca.
                if (File.Exists(antigo))
                {
                    if (!File.Exists(exeAtual)) File.Move(antigo, exeAtual);
                    throw;
                }
                File.Move(temporario, exeAtual, overwrite: true);
            }
            catch
            {
                if (!File.Exists(exeAtual) && File.Exists(antigo)) File.Move(antigo, exeAtual);
                throw;
            }
        }
        finally
        {
            try { if (criou) File.Delete(temporario); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        try { File.Delete(antigo); } catch (IOException) { } catch (UnauthorizedAccessException) { } // em uso: sai na próxima abertura
    }

    /// <summary>Remove sobras identificadas pelo nome gerado, sem interromper outra janela.</summary>
    public static int LimparAntigos(string pasta) =>
        LimparGerados(pasta, PrefixoAntigo, SufixoAntigo, aguardarUmDia: false) +
        LimparGerados(pasta, "novo-", ".exe.tmp", aguardarUmDia: true);

    internal static int LimparDownloads(string pasta) =>
        LimparGerados(pasta, NomeExecutavelPublicado + ".", ".part", aguardarUmDia: true);

    static int LimparGerados(string pasta, string prefixo, string sufixo, bool aguardarUmDia)
    {
        int apagados = 0;
        var limite = DateTime.UtcNow.AddDays(-1);
        try
        {
            foreach (var f in Directory.EnumerateFiles(pasta, prefixo + "*" + sufixo))
                try
                {
                    var nome = Path.GetFileName(f);
                    if (nome.Length != prefixo.Length + 32 + sufixo.Length ||
                        !nome.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase) ||
                        !nome.EndsWith(sufixo, StringComparison.OrdinalIgnoreCase) ||
                        !Guid.TryParseExact(nome.AsSpan(prefixo.Length, 32), "N", out _) ||
                        aguardarUmDia && File.GetLastWriteTimeUtc(f) >= limite) continue;
                    File.Delete(f);
                    apagados++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return apagados;
    }

    /// <summary>"2.0.5 · compilação 20261116021306" (ou "compilação de desenvolvimento"); a versão sai na forma exibida ("1.0").</summary>
    public static string TextoVersao(string versao, string? compilacao) =>
        VersaoExibida(versao) + " · " + (CompilacaoValida(compilacao) ? "compilação " + compilacao : "compilação de desenvolvimento");

    /// <summary>A versão como o usuário a vê (1.0.0): sem a terceira parte quando ela é zero ("1.0.0" → "1.0", "1.0.0.0" → "1.0");
    /// "0.6.8" e "1.2.3" ficam como estão. A versão técnica (manifesto, metadados do .exe, recibos) continua com as três partes.</summary>
    public static string VersaoExibida(string? versao)
    {
        if (string.IsNullOrWhiteSpace(versao)) return "";
        var partes = versao.Trim().Split('.');
        if (partes.Length < 2 || !partes.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))) return versao.Trim();
        var n = partes.Length;
        var minimo = int.TryParse(partes[0], out var principal) && principal >= 2 ? 3 : 2;
        while (n > minimo && partes[n - 1].TrimStart('0').Length == 0) n--;
        return string.Join('.', partes.Take(n));
    }
}
