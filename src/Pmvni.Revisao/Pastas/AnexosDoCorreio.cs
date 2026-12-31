using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Pmvni.Revisao;

/// <summary>Comprovante em memória de uma cópia feita por "Salvar no processo".</summary>
public sealed record ArquivoSalvo(string Caminho, long Tamanho, DateTime AlteradoUtc)
{
    internal string? Sha256 { get; init; }
}

/// <summary>Resultado de uma cópia de anexos: os arquivos criados e os que falharam (nome e motivo).</summary>
public sealed record CopiaDeAnexos(IReadOnlyList<ArquivoSalvo> Salvos, IReadOnlyList<string> Falhas);

/// <summary>2026-12-04, ligação do e-mail com o processo: a parte sem interface de "Salvar no processo" (módulo E-mail). Acha a pasta do
/// processo pelo número e ano do assunto, lista as subpastas de um processo, dá nomes que nunca sobrescrevem (" (2)", " (3)"…), copia os
/// anexos que o módulo E-mail baixou e desfaz só o que a própria cópia criou. Tudo síncrono, para <c>Task.Run</c>.</summary>
public static class AnexosDoCorreio
{
    // Em uma data como 14/12/2026, o mês e o ano não identificam o processo 12/2026.
    static readonly Regex NumeroNoAssunto = new(@"\b(?<!\b[0-9]{1,2}\s*[/–-]\s*)([0-9]{1,6})\s*[/–-]\s*(20[0-9]{2})\b", RegexOptions.CultureInvariant);
    const string Indicador = @"(?:n[ºo°.]{1,2}|n[uú]mero)";
    static readonly Regex ProcessoExplicito = new(
        @"\b(?:processo(?:\s+administrativo)?|protocolo|proc\.?)\s*(?:" + Indicador + @"\s*)?(?:[:#-]\s*)?([0-9]{1,6})\s*[/–-]\s*(20[0-9]{2})\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly Regex OutraReferencia = new(
        @"(?:[0-9][.,]|\b(?:lei|lc|complementar|decreto|portaria|resolu[çc][ãa]o|of[ií]cio|memorando|edital|contrato)(?:\s+(?:municipal|estadual|federal))?\s*(?:" + Indicador + @"\s*)?(?:[:#–-]\s*)?)\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.RightToLeft);
    static readonly Regex Reservados = new(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\..*)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly char[] InvalidosNome = [.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    const int NiveisDeSubpasta = 2;
    const int MaximoNome = 150;

    static bool Ilegivel(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    /// <summary>Se o assunto não indicar um único processo, o usuário escolhe onde salvar os anexos.</summary>
    public static (int Numero, int Ano)? DoAssunto(string? assunto) =>
        DaLista(assunto, null);

    /// <summary>Usa apenas o texto disponível na lista. Uma prévia só identifica o processo
    /// quando o assunto não tem candidato e o trecho menciona o processo ou protocolo.</summary>
    public static (int Numero, int Ano)? DaLista(string? assunto, string? previa)
    {
        static IEnumerable<Match> Candidatos(string texto) => ProcessoExplicito.Matches(texto)
            .Concat(NumeroNoAssunto.Matches(texto).Where(m => !OutraReferencia.IsMatch(texto.AsSpan(0, m.Index))));

        // Uma prévia parcial não pode desempatar o assunto nem substituir seu número.
        var candidatos = Candidatos(assunto ?? "");
        if (!string.IsNullOrEmpty(previa) && !candidatos.Any() && ProcessoExplicito.IsMatch(previa))
            candidatos = Candidatos(previa);
        return Unico(candidatos) is { Numero: > 0 } processo ? processo : null;
    }

    static (int Numero, int Ano)? Unico(IEnumerable<Match> candidatos)
    {
        (int Numero, int Ano)? unico = null;
        foreach (var m in candidatos)
        {
            var chave = (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            if (unico is { } anterior && anterior != chave) return null;
            unico = chave;
        }
        return unico;
    }

    /// <summary>As pastas do processo <paramref name="numero"/>/<paramref name="ano"/> na lista já lida (regra do <see cref="CriacaoProcesso.EhDoProcesso"/>):
    /// zeros à esquerda e "FINALIZADO - …" valem, inclusive em pastas de anos distintos.</summary>
    public static IReadOnlyList<Processo> Localizar(IEnumerable<Processo> processos, int numero, int ano) =>
        numero < 0 ? [] : processos.Where(p => CriacaoProcesso.EhDoProcesso(p, numero, ano)).ToList();

    /// <summary>A pasta de processos está na rede (caminho \\servidor\… ou unidade mapeada): fora do ar, nada é salvo.</summary>
    public static bool NaRede(string raiz)
    {
        if (string.IsNullOrWhiteSpace(raiz)) return false;
        if (raiz.StartsWith(@"\\", StringComparison.Ordinal) || raiz.StartsWith("//", StringComparison.Ordinal)) return true;
        try
        {
            var unidade = Path.GetPathRoot(Path.GetFullPath(raiz));
            return unidade is { Length: > 0 } && new DriveInfo(unidade).DriveType == DriveType.Network;
        }
        catch (Exception e) when (Ilegivel(e)) { return false; }
    }

    /// <summary>As subpastas do processo até dois níveis (<c>DOCUMENTOS</c>, <c>PROJETO</c>, <c>PROJETO\INICIAL</c>, <c>DESPACHO 01 - …</c>),
    /// relativas à pasta do processo, pais antes dos filhos. Ficam de fora links, pastas ocultas ou do sistema e as que começam com ponto
    /// (<c>.pmvni-ai</c>, dados do app).</summary>
    public static IReadOnlyList<string> Subpastas(string pastaProcesso)
    {
        var lista = new List<string>();
        void Ler(string pasta, string relativo, int nivel)
        {
            IEnumerable<string> filhas;
            try { filhas = Directory.EnumerateDirectories(pasta).ToList(); }
            catch (Exception e) when (Ilegivel(e)) { return; }
            foreach (var filha in filhas.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
            {
                var nome = Path.GetFileName(filha);
                if (string.IsNullOrEmpty(nome) || nome.StartsWith('.')) continue;
                try
                {
                    var info = new DirectoryInfo(filha);
                    if (info.LinkTarget is not null || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                }
                catch (Exception e) when (Ilegivel(e)) { continue; }
                var rel = relativo.Length == 0 ? nome : Path.Combine(relativo, nome);
                lista.Add(rel);
                if (nivel < NiveisDeSubpasta) Ler(filha, rel, nivel + 1);
            }
        }
        Ler(pastaProcesso, "", 1);
        return lista;
    }

    /// <summary>A subpasta marcada no diálogo: a última escolhida, se existe neste processo (sem diferenciar maiúsculas); senão
    /// <c>DOCUMENTOS</c>, se existe; senão nenhuma (-1).</summary>
    public static int Preferida(IReadOnlyList<string> subpastas, string? ultima)
    {
        int Achar(string? nome) => nome is null ? -1 : subpastas.ToList().FindIndex(s => string.Equals(s, nome.Trim().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
        var i = Achar(ultima);
        return i >= 0 ? i : Achar("DOCUMENTOS");
    }

    /// <summary>Nome de subpasta nova digitado pelo usuário: o motivo da recusa, ou null se servir. Aceita um nível ou um caminho relativo
    /// (<c>PROJETO\REVISÃO 03</c>), nunca subir de pasta, caminho absoluto, caractere inválido, nome reservado do Windows nem ponto ou
    /// espaço no fim.</summary>
    public static string? MotivoSubpastaInvalida(string? nome)
    {
        var t = (nome ?? "").Trim();
        if (t.Length == 0) return "Digite o nome da subpasta.";
        if (Path.IsPathRooted(t) || t.Contains(':')) return "Use um nome de pasta, não um caminho completo.";
        var partes = t.Split(['\\', '/']);
        foreach (var p in partes)
        {
            if (p.Length == 0) return "O nome tem barras demais.";
            if (p is "." or "..") return "A subpasta precisa ficar dentro da pasta do processo.";
            if (p.IndexOfAny(InvalidosNome) >= 0) return "O nome não pode ter \\ / : * ? \" < > |.";
            if (p.EndsWith('.') || p.EndsWith(' ') || p.StartsWith(' ')) return "O nome não pode começar com espaço nem terminar com ponto ou espaço.";
            if (Reservados.IsMatch(p)) return $"\"{p}\" é um nome reservado do Windows.";
            if (p.StartsWith('.')) return "O nome não pode começar com ponto.";
        }
        if (t.Length > 120) return "O nome é longo demais.";
        return null;
    }

    /// <summary>A subpasta (já validada por <see cref="MotivoSubpastaInvalida"/>) dentro do processo, com as barras do Windows.</summary>
    public static string CaminhoDaSubpasta(string pastaProcesso, string subpasta)
    {
        var relativo = string.Join(Path.DirectorySeparatorChar, subpasta.Trim().Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries));
        var raiz = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pastaProcesso));
        var alvo = Path.GetFullPath(Path.Combine(raiz, relativo));
        if (!Dentro(raiz, alvo)) throw new ArgumentException("A subpasta precisa ficar dentro da pasta do processo.", nameof(subpasta));
        return alvo;
    }

    /// <summary><paramref name="caminho"/> fica dentro de <paramref name="pasta"/> (sem ser ela mesma), depois de resolver ".." e barras.</summary>
    public static bool Dentro(string pasta, string caminho)
    {
        try
        {
            var p = Path.GetFullPath(pasta);
            if (!Path.EndsInDirectorySeparator(p)) p += Path.DirectorySeparatorChar;
            var completo = Path.TrimEndingDirectorySeparator(Path.GetFullPath(caminho));
            return completo.Length > p.Length && completo.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (Ilegivel(e)) { return false; }
    }

    /// <summary>Depois de baixar os anexos, confira a pasta escolhida antes de criar a subpasta ou gravar.</summary>
    public static void ValidarDestino(string raizEscolhida, string raizAtual, string processo, string destino)
    {
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(raizEscolhida)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(raizAtual)), StringComparison.OrdinalIgnoreCase) ||
            !Dentro(raizAtual, processo) || !Dentro(processo, destino))
            throw new IOException("A pasta de processos mudou. Confira a seleção antes de salvar novamente.");
        if (!Directory.Exists(processo) || new DirectoryInfo(raizAtual).LinkTarget != null)
            throw new IOException("A pasta do processo está indisponível ou a raiz é um atalho.");
        for (var dir = new DirectoryInfo(destino); dir != null && Dentro(raizAtual, dir.FullName); dir = dir.Parent)
            if (dir.LinkTarget is not null) throw new IOException("A subpasta contém um atalho.");
    }

    /// <summary>Nome de arquivo seguro para o Windows a partir do nome do anexo: caracteres inválidos viram "_", sem ponto ou espaço no fim,
    /// nome reservado ganha "_" na frente, até 150 caracteres (mantendo a extensão); vazio vira "anexo".</summary>
    public static string NomeDeArquivo(string? nome)
    {
        var limpo = new string((nome ?? "").Select(c => char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'
            || Array.IndexOf(InvalidosNome, c) >= 0 ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (limpo.Length == 0 || limpo.All(c => c == '_' || c == '.')) limpo = "anexo";
        if (Reservados.IsMatch(limpo)) limpo = "_" + limpo;
        if (limpo.Length > MaximoNome)
        {
            var ext = Path.GetExtension(limpo);
            if (ext.Length > 20) ext = "";
            limpo = limpo[..(MaximoNome - ext.Length)].TrimEnd('.', ' ') + ext;
        }
        return limpo;
    }

    /// <summary>O caminho em <paramref name="pasta"/> para <paramref name="nome"/> que ainda não existe: "nome.ext", "nome (2).ext",
    /// "nome (3).ext"… (nunca sobrescreve). <paramref name="reservados"/>: caminhos já prometidos nesta mesma operação.</summary>
    public static string CaminhoLivre(string pasta, string nome, ISet<string>? reservados = null)
    {
        var seguro = NomeDeArquivo(nome);
        var baseNome = Path.GetFileNameWithoutExtension(seguro);
        var ext = Path.GetExtension(seguro);
        var caminho = Path.Combine(pasta, seguro);
        for (var i = 2; Ocupado(caminho); i++)
            caminho = Path.Combine(pasta, string.Create(CultureInfo.InvariantCulture, $"{baseNome} ({i}){ext}"));
        return caminho;

        bool Ocupado(string c) => reservados?.Contains(c) == true || File.Exists(c) || Directory.Exists(c);
    }

    /// <summary>Copia cada (origem, nome do anexo) para <paramref name="destino"/> com <see cref="CaminhoLivre"/>: nunca sobrescreve, nem se
    /// outro programa criar o mesmo nome no meio da cópia (tenta o próximo número). Uma falha não para os outros arquivos.</summary>
    public static CopiaDeAnexos Copiar(string destino, IEnumerable<(string Origem, string Nome)> arquivos, CancellationToken ct = default, Action? validar = null)
    {
        ct.ThrowIfCancellationRequested();
        validar?.Invoke();
        Directory.CreateDirectory(destino);
        var salvos = new List<ArquivoSalvo>();
        var falhas = new List<string>();
        var prometidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (origem, nome) in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                validar?.Invoke();
                salvos.Add(CopiarUm(origem, destino, nome, prometidos, ct, validar));
            }
            catch (Exception e) when (Ilegivel(e))
            {
                falhas.Add($"{NomeDeArquivo(nome)}: {e.Message}");
            }
        }
        return new CopiaDeAnexos(salvos, falhas);
    }

    static ArquivoSalvo CopiarUm(string origem, string destino, string nome, HashSet<string> prometidos, CancellationToken ct, Action? validar)
    {
        // A origem local fica estável durante a leitura e a cópia. File.Copy preserva os metadados do anexo.
        using var leitura = File.Open(origem, FileMode.Open, FileAccess.Read, FileShare.Read);
        var tamanho = leitura.Length;
        var hash = Convert.ToHexString(SHA256.HashData(leitura));
        ct.ThrowIfCancellationRequested();
        var temporario = Path.Combine(destino, ".pmvni-correio-" + Guid.NewGuid().ToString("N") + ".tmp");
        validar?.Invoke();
        File.Copy(origem, temporario, overwrite: false);
        var publicado = false;
        try
        {
            var info = new FileInfo(temporario);
            if (info.Length != tamanho) throw new IOException("A cópia do anexo está incompleta.");
            var data = info.LastWriteTimeUtc;
            for (int tentativa = 0; ; tentativa++)
            {
                ct.ThrowIfCancellationRequested();
                var alvo = CaminhoLivre(destino, nome, prometidos);
                validar?.Invoke();
                prometidos.Add(alvo);
                try { File.Move(temporario, alvo, overwrite: false); }
                catch (IOException) when (tentativa < 20 && (File.Exists(alvo) || Directory.Exists(alvo))) { continue; }
                publicado = true;
                return new ArquivoSalvo(alvo, tamanho, data) { Sha256 = hash };
            }
        }
        finally
        {
            if (!publicado)
                try { File.Delete(temporario); }
                catch (Exception e) when (Ilegivel(e)) { /* Somente o temporário desta tentativa. */ }
        }
    }

    /// <summary>Preserva os arquivos em uso, sem comprovante ou com data, tamanho ou conteúdo diferente da cópia.</summary>
    public static (int Apagados, IReadOnlyList<string> Mantidos) Desfazer(IEnumerable<ArquivoSalvo> salvos)
    {
        var apagados = 0;
        var mantidos = new List<string>();
        foreach (var s in salvos)
        {
            try
            {
                var info = new FileInfo(s.Caminho);
                if (!info.Exists) continue;
                if (s.Sha256 is not null && info.LinkTarget is null && ApagarSeIgual(info, s)) apagados++;
                else mantidos.Add(s.Caminho);
            }
            catch (Exception e) when (Ilegivel(e)) { mantidos.Add(s.Caminho); }
        }
        return (apagados, mantidos);
    }

    static bool ApagarSeIgual(FileInfo info, ArquivoSalvo salvo)
    {
        using (var entrada = OperatingSystem.IsWindows()
            ? info.Create(FileMode.Open, FileSystemRights.Read | FileSystemRights.Delete, FileShare.None, 65536, FileOptions.SequentialScan, null)
            : info.Open(FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (entrada.Length != salvo.Tamanho || File.GetLastWriteTimeUtc(entrada.SafeFileHandle) != salvo.AlteradoUtc ||
                Convert.ToHexString(SHA256.HashData(entrada)) != salvo.Sha256) return false;

            // No Windows, marque para exclusão pelo mesmo identificador exclusivo usado para conferir os bytes.
            // Fechar antes e excluir pelo nome permitiria que a ação atingisse outro arquivo.
            if (OperatingSystem.IsWindows())
            {
                const int fileDispositionInfo = 4;
                byte apagar = 1;
                return SetFileInformationByHandle(entrada.SafeFileHandle, fileDispositionInfo, ref apagar, sizeof(byte));
            }
        }
        info.Delete();
        return true;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetFileInformationByHandle(SafeFileHandle arquivo, int classe, ref byte excluir, int tamanho);
}
