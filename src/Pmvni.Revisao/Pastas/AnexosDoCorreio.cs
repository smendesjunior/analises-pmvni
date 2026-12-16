using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Um arquivo que "Salvar no processo" criou, com o tamanho e a data que tinha ao ser gravado: o "Desfazer" só apaga o que
/// continua igual.</summary>
public sealed record ArquivoSalvo(string Caminho, long Tamanho, DateTime AlteradoUtc);

/// <summary>Resultado de uma cópia de anexos: os arquivos criados e os que falharam (nome e motivo).</summary>
public sealed record CopiaDeAnexos(IReadOnlyList<ArquivoSalvo> Salvos, IReadOnlyList<string> Falhas);

/// <summary>2026-12-04, ligação do e-mail com o processo: a parte sem interface de "Salvar no processo" (módulo E-mail). Acha a pasta do
/// processo pelo número e ano do assunto, lista as subpastas de um processo, dá nomes que nunca sobrescrevem (" (2)", " (3)"…), copia os
/// anexos que a extensão do e-mail baixou e desfaz só o que a própria cópia criou. Tudo síncrono, para <c>Task.Run</c>.</summary>
public static class AnexosDoCorreio
{
    // Em uma data como 14/12/2026, o mês e o ano não identificam o processo 12/2026.
    static readonly Regex NumeroNoAssunto = new(@"\b(?<!\b[0-9]{1,2}\s*/\s*)([0-9]{1,6})\s*/\s*(20[0-9]{2})\b", RegexOptions.CultureInvariant);
    static readonly Regex Reservados = new(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\..*)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly char[] InvalidosNome = [.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    const int NiveisDeSubpasta = 2;
    const int MaximoNome = 150;

    static bool Ilegivel(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    /// <summary>Se o assunto não indicar um único processo, o usuário escolhe onde salvar os anexos.</summary>
    public static (int Numero, int Ano)? DoAssunto(string? assunto)
    {
        (int Numero, int Ano)? unico = null;
        foreach (Match m in NumeroNoAssunto.Matches(assunto ?? ""))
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
            var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(caminho).StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (Ilegivel(e)) { return false; }
    }

    /// <summary>Nome de arquivo seguro para o Windows a partir do nome do anexo: caracteres inválidos viram "_", sem ponto ou espaço no fim,
    /// nome reservado ganha "_" na frente, até 150 caracteres (mantendo a extensão); vazio vira "anexo".</summary>
    public static string NomeDeArquivo(string? nome)
    {
        var limpo = new string((nome ?? "").Select(c => c < 32 || Array.IndexOf(InvalidosNome, c) >= 0 ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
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

        bool Ocupado(string c) => File.Exists(c) || Directory.Exists(c) || reservados?.Contains(c) == true;
    }

    /// <summary>Copia cada (origem, nome do anexo) para <paramref name="destino"/> com <see cref="CaminhoLivre"/>: nunca sobrescreve, nem se
    /// outro programa criar o mesmo nome no meio da cópia (tenta o próximo número). Uma falha não para os outros arquivos.</summary>
    public static CopiaDeAnexos Copiar(string destino, IEnumerable<(string Origem, string Nome)> arquivos, CancellationToken ct = default)
    {
        Directory.CreateDirectory(destino);
        var salvos = new List<ArquivoSalvo>();
        var falhas = new List<string>();
        var prometidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (origem, nome) in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                for (var tentativa = 0; ; tentativa++)
                {
                    var alvo = CaminhoLivre(destino, nome, prometidos);
                    try
                    {
                        File.Copy(origem, alvo, overwrite: false);
                        prometidos.Add(alvo);
                        var info = new FileInfo(alvo);
                        salvos.Add(new ArquivoSalvo(alvo, info.Length, info.LastWriteTimeUtc));
                        break;
                    }
                    catch (IOException) when (tentativa < 20 && File.Exists(alvo))
                    {
                        prometidos.Add(alvo);   // outro programa criou o nome entre a conferência e a cópia: vai o próximo número
                    }
                }
            }
            catch (Exception e) when (Ilegivel(e))
            {
                falhas.Add($"{NomeDeArquivo(nome)}: {e.Message}");
            }
        }
        return new CopiaDeAnexos(salvos, falhas);
    }

    /// <summary>"Desfazer": apaga só os arquivos desta operação que continuam como foram gravados (mesmo tamanho e mesma data). Os que foram
    /// alterados, movidos ou não puderam ser apagados ficam e voltam em <c>Mantidos</c>.</summary>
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
                if (info.Length != s.Tamanho || info.LastWriteTimeUtc != s.AlteradoUtc || info.LinkTarget is not null)
                {
                    mantidos.Add(s.Caminho);
                    continue;
                }
                info.Delete();
                apagados++;
            }
            catch (Exception e) when (Ilegivel(e)) { mantidos.Add(s.Caminho); }
        }
        return (apagados, mantidos);
    }
}
