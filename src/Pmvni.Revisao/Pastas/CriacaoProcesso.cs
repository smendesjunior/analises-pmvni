using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Criar o processo como o <c>criar</c> do <c>pasta_processo.py</c> do kit (desenho §12.3): <c>&lt;raiz&gt;\&lt;ano&gt;\&lt;nº&gt; - &lt;ano&gt; - &lt;REQUERENTE&gt;</c>
/// com <c>DOCUMENTOS</c> e <c>PROJETO\INICIAL</c>. Se já existe pasta desse número e ano (inclusive "FINALIZADO - …" ou "0007-2099 - …"),
/// usa a existente, sem renomear nem duplicar.</summary>
public static class CriacaoProcesso
{
    static readonly Regex Invalidos = new(@"[<>:""/\\|?*\x00-\x1f]", RegexOptions.CultureInvariant);
    static readonly Regex Espacos = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Maiúsculas, sem acentos, caracteres inválidos de nome de pasta e espaços repetidos viram um espaço; sem ponto no fim; até 80 caracteres.</summary>
    public static string NomeRequerente(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        var limpo = Espacos.Replace(Invalidos.Replace(sb.ToString().Normalize(NormalizationForm.FormC), " "), " ").Trim(' ', '.').ToUpperInvariant();
        if (limpo.Length > 80)
        {
            var limite = char.IsHighSurrogate(limpo[79]) ? 79 : 80;
            limpo = limpo[..limite].TrimEnd(' ', '.');
        }
        if (limpo.Length == 0) throw new ArgumentException("Informe o nome do requerente.", nameof(s));
        return limpo;
    }

    internal static bool EhDoProcesso(Processo p, int numero, int ano)
    {
        if (p.Numero == numero && p.Ano == ano) return true;
        var m = Regex.Match(p.NomePasta, @"^FINALIZADO\s*-\s*0*(?<n>[0-9]{1,7})\s*-\s*(?<a>[0-9]{4})(?:\s*-|\s*$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        return m.Success
            && int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) == numero
            && int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture) == ano;
    }

    /// <summary>Como o <c>localizar</c> do <c>pasta_processo.py</c> do kit: as pastas do processo (mesmo número e ano, inclusive "FINALIZADO - …",
    /// zeros à esquerda e "16488-2026 - …"), primeiro na pasta do ano do protocolo; se lá não houver, em qualquer ano. Número parcial não
    /// confunde ("1622" não acha o 16229).</summary>
    public static IReadOnlyList<Processo> Localizar(string raiz, string identificador, int ano) =>
        Localizar(Processos.Listar(raiz, CancellationToken.None).Itens, identificador, ano);

    public static IReadOnlyList<Processo> Localizar(IEnumerable<Processo> processos, string identificador, int ano)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identificador);
        identificador = identificador.Trim();
        var chave = new ProtocoloProcesso(identificador, ano);
        var todos = processos.Where(p =>
            (p.Ano == ano && p.Identificador is { Length: > 0 } id && new ProtocoloProcesso(id, ano) == chave)
            || (chave.Numero is { } numero && EhDoProcesso(p, numero, ano))).ToList();
        var anoTexto = ano.ToString(CultureInfo.InvariantCulture);
        var noAno = todos.Where(p => Path.GetFileName(Path.GetDirectoryName(p.Pasta)) == anoTexto).ToList();
        return noAno.Count > 0 ? noAno : todos;
    }

    /// <summary>Cria (ou reutiliza) a pasta do processo. <c>Criado</c> é false quando já existia.</summary>
    public static (Processo Processo, bool Criado) Criar(string raiz, int numero, int ano, string requerente)
    {
        if (numero < 1 || numero > 9999999) throw new ArgumentException("Informe o número do processo.", nameof(numero));
        return Criar(raiz, numero.ToString(CultureInfo.InvariantCulture), ano, requerente);
    }

    public const string ArquivoIdentificador = ".PMVNI-IDENTIFICADOR.TXT";

    // O leitor de pastas antigas remove estes prefixos. Se fazem parte do protocolo
    // informado, conservar o valor literal no marcador, sem alterar os nomes de despacho.
    internal static string ComponenteDaPasta(string id) =>
        Regex.IsMatch(id, @"^(?:(?:PROCESSO|PROCC?|PETI[ÇC][ÃA]O)(?:\d|[._-][\p{L}\p{Nd}])|FINALIZADO-[\p{L}\p{Nd}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            ? Codificado(id) : Componente(id);

    internal static string Componente(string id)
    {
        if (id.Length <= 120 && !id.StartsWith("PMVNI-ID-", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(id, @"^[\p{L}\p{Nd}][\p{L}\p{Nd}._-]*\z", RegexOptions.CultureInvariant))
            return id;
        return Codificado(id);
    }

    static string Codificado(string id)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(id));
        return "PMVNI-ID-" + Convert.ToHexString(hash);
    }

    public static (Processo Processo, bool Criado) Criar(string raiz, string identificador, int ano, string requerente)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identificador);
        identificador = identificador.Trim();
        if (ano is < 1900 or > 2099) throw new ArgumentException("Informe o ano do protocolo (ex.: 2026).", nameof(ano));
        if (!Directory.Exists(raiz)) throw new DirectoryNotFoundException("A pasta de processos não foi encontrada: " + raiz);
        var nome = NomeRequerente(requerente);

        var chave = new ProtocoloProcesso(identificador, ano);
        // A trava fica na raiz compartilhada e existe só enquanto a pasta é localizada ou criada.
        // Dois computadores usando nomes de requerente diferentes devem procurar de novo sob a mesma trava.
        using var trava = TravarCriacao(raiz, chave);
        var componente = ComponenteDaPasta(identificador);
        var processos = Processos.Listar(raiz, CancellationToken.None).Itens;
        // Quando o marcador está bloqueado ou ilegível, a listagem conserva o código da pasta.
        // A coincidência impede criar uma segunda pasta, mas não autoriza escolher a primeira sem conferência.
        if (componente != identificador && processos.Any(p => p.Ano == ano &&
            string.Equals(p.Identificador, componente, StringComparison.OrdinalIgnoreCase)))
            throw new IOException($"Não foi possível conferir o identificador da pasta de {identificador}/{ano}. Confira o arquivo {ArquivoIdentificador} e tente de novo.");
        var existentes = Localizar(processos, identificador, ano);
        // Como o uma_pasta do kit: mais de uma pasta para o processo é o usuário quem decide; nada é criado nem escolhido.
        if (existentes.Count > 1)
            throw new IOException("Há mais de uma pasta para o processo " + identificador + "/" + ano.ToString(CultureInfo.InvariantCulture)
                                  + ": " + string.Join(" | ", existentes.Select(p => p.Pasta)) + ". O editor não escolhe uma delas: junte as duas "
                                  + "numa pasta só, ou renomeie a que não é deste processo, e tente de novo.");
        if (existentes.Count == 1) return (existentes[0], false);
        var anoTexto = ano.ToString(CultureInfo.InvariantCulture);

        var pastaAno = Path.Combine(raiz, anoTexto);
        if (Directory.Exists(pastaAno) && new DirectoryInfo(pastaAno).LinkTarget is not null)
            throw new IOException($"A pasta {anoTexto} é um atalho (link); o editor não cria processos nela.");

        var pasta = Path.Combine(raiz, anoTexto, string.Create(CultureInfo.InvariantCulture, $"{componente} - {ano} - {nome}"));
        Directory.CreateDirectory(pasta);
        if (Processos.EhLink(pasta)) throw new IOException("A pasta do processo é um link.");
        if (componente != identificador)
        {
            var arquivo = Path.Combine(pasta, ArquivoIdentificador);
            var temp = ArquivoGerado.Caminho(Path.Combine(pasta, Guid.NewGuid().ToString("N") + ".tmp"));
            try
            {
                File.WriteAllText(temp, identificador);
                try { File.Move(temp, arquivo); }
                catch (IOException) when (File.Exists(arquivo) && !Processos.EhLink(arquivo) && File.ReadAllText(arquivo) == identificador) { }
            }
            finally { File.Delete(temp); }
        }
        Directory.CreateDirectory(Path.Combine(pasta, "DOCUMENTOS"));
        Directory.CreateDirectory(Path.Combine(pasta, "PROJETO", "INICIAL"));
        return (new Processo(pasta, Path.GetFileName(pasta), chave.Numero, ano, nome) { Identificador = identificador }, true);
    }

    static FileStream TravarCriacao(string raiz, ProtocoloProcesso chave)
    {
        var caminho = Path.Combine(raiz, "." + Codificado(chave.ToString()) + ".tmp");
        var inicio = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(caminho, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
            // Ao reabrir logo após DeleteOnClose, o Windows pode manter o nome em
            // exclusão pendente (ERROR_ACCESS_DENIED). Repetir só a criação exclusiva
            // por um intervalo curto. Uma recusa persistente mantém o erro original.
            catch (UnauthorizedAccessException e) when (OperatingSystem.IsWindows() &&
                (e.HResult & 0xffff) == 5 && inicio.ElapsedMilliseconds < 200)
            {
                Thread.Sleep(40);
            }
            catch (IOException e) when ((e.HResult & 0xffff) is 32 or 80 or 183)
            {
                if (inicio.Elapsed >= TimeSpan.FromSeconds(10))
                    throw new IOException($"A criação do processo {chave} já está em andamento. Confira as pastas antes de tentar novamente.", e);
                Thread.Sleep(40);
            }
        }
    }
}
