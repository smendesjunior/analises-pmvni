using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Nomes de pastas do processo para o arquivo institucional. A separação dos níveis
/// cabe ao servidor IMAP. Aqui só são consultados diretórios, sem abrir ou copiar arquivos.</summary>
public sealed record DestinoArquivoImap(string[] Pasta, IReadOnlyList<string[]> Estrutura)
{
    const string Projetos = "PROJETO", Aprovado = "PROJETO APROVADO", Despachos = "DESPACHOS";
    static readonly Regex Protocolo = new(
        @"^(?<id>[\p{L}\p{Nd}][\p{L}\p{Nd} ._/-]*?)\s*(?:[/\\_-]|\s)\s*(?<ano>(?:19|20)[0-9]{2})\z",
        RegexOptions.CultureInvariant);

    public static DestinoArquivoImap Projeto(string? raizProcessos, string? arquivoOriginal,
        string? peticao, string? requerente, DateOnly data) =>
        Montar(raizProcessos, Caminho(arquivoOriginal)?.Parent, null, peticao, requerente, data);

    public static DestinoArquivoImap Despacho(string? raizProcessos, string? pastaProcesso,
        string pastaEntrega, string? peticao, string? requerente, DateOnly data)
    {
        var entrega = Caminho(pastaEntrega);
        var nome = entrega?.Name ?? pastaEntrega;
        // A emissão avulsa pode ter sido salva diretamente em qualquer pasta do computador.
        // Nesse caso, não publique o nome da pasta escolhida nem percorra seus vizinhos.
        var etapa = Etapas.ComData.IsMatch(nome) && Etapas.NomeParaCriar(nome, "") is { } valida
            ? valida : data.ToString("'DESPACHO 01 - 'yyyy-MM-dd", CultureInfo.InvariantCulture);
        var indicada = Caminho(pastaProcesso);
        var processo = indicada ?? (etapa == nome ? entrega?.Parent : null);
        if (string.IsNullOrWhiteSpace(raizProcessos) && indicada?.Parent is { } pai &&
            Ano(pai.Name) && Interpretar(indicada).Ano != null) raizProcessos = pai.Parent?.FullName;
        return Montar(raizProcessos, processo, etapa, peticao, requerente, data);
    }

    static DestinoArquivoImap Montar(string? raizProcessos, DirectoryInfo? origem, string? etapa,
        string? peticao, string? requerente, DateOnly data)
    {
        var texto = peticao?.Trim() ?? "";
        var protocolo = Protocolo.Match(texto);
        var ano = protocolo.Success ? protocolo.Groups["ano"].Value : data.ToString("yyyy", CultureInfo.InvariantCulture);
        var numero = protocolo.Success ? protocolo.Groups["id"].Value.Trim() : texto;
        var id = numero.Length == 0 || numero.Equals("SEM_PROCESSO", StringComparison.OrdinalIgnoreCase) ||
            !protocolo.Success && !Regex.IsMatch(numero, @"^[0-9]{1,9}[\p{L}]{0,3}\z")
            ? null : CriacaoProcesso.ComponenteDaPasta(numero);
        var nome = NomeRequerente(requerente);
        var raiz = Caminho(raizProcessos);
        var processo = Localizar(raiz, origem, id, protocolo.Success ? ano : null, nome, etapa == null);
        var nomePasta = processo?.Name ?? $"{id ?? "SEM PROCESSO"} - {ano} - {nome ?? "REQUERENTE NÃO INFORMADO"}";
        string[] baseProcesso = ["PROCESSOS", processo?.Parent?.Name ?? ano, nomePasta];

        var pastas = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        void Incluir(params string[] partes) => pastas.TryAdd(string.Join('/', partes), [.. baseProcesso, .. partes]);
        Incluir("DOCUMENTOS");
        Incluir(Projetos);
        Incluir(Projetos, "INICIAL");
        Incluir(Projetos, Aprovado);
        Incluir(Despachos);
        if (etapa != null) Incluir(Despachos, etapa);

        if (processo != null)
        {
            const int ProfundidadeMaxima = 4;
            const int LimitePastas = 64;
            var fila = new Queue<(DirectoryInfo Pasta, string[] Partes)>();
            fila.Enqueue((processo, []));
            while (fila.TryDequeue(out var atual) && pastas.Count < LimitePastas)
            {
                if (atual.Partes.Length >= ProfundidadeMaxima) continue;
                foreach (var filha in Filhas(atual.Pasta))
                {
                    if (pastas.Count >= LimitePastas) break;
                    // As etapas antigas ficam diretamente no processo no PC e na rede.
                    string[] partes = atual.Partes.Length == 0 && Etapas.ComData.IsMatch(filha.Name)
                        ? [Despachos, filha.Name] : [.. atual.Partes, filha.Name];
                    Incluir(partes);
                    fila.Enqueue((filha, partes));
                }
            }
        }
        return new([.. baseProcesso, etapa == null ? Projetos : Despachos, etapa ?? Aprovado], pastas.Values.ToArray());
    }

    static DirectoryInfo? Localizar(DirectoryInfo? raiz, DirectoryInfo? origem,
        string? id, string? ano, string? nome, bool prancha)
    {
        if (raiz == null || origem == null && !prancha || !DiretorioSeguro(raiz)) return null;

        if (origem != null && AnexosDoCorreio.Dentro(raiz.FullName, origem.FullName))
        {
            var partes = Path.GetRelativePath(raiz.FullName, origem.FullName).Split(Path.DirectorySeparatorChar);
            if (partes.Length >= 2 && Ano(partes[0]))
            {
                var pasta = new DirectoryInfo(Path.Combine(raiz.FullName, partes[0], partes[1]));
                if (DiretorioSeguro(pasta.Parent!) && DiretorioSeguro(pasta) &&
                    (id == null || Corresponde(Interpretar(pasta), id, ano))) return pasta;
            }
        }

        // Uma prancha pode ter sido aberta fora do processo. Só procure pelo protocolo
        // completo no ano informado. Nunca desça nas pastas de outros processos.
        if (id == null || ano == null || !prancha) return null;
        var pastaAno = new DirectoryInfo(Path.Combine(raiz.FullName, ano));
        if (!DiretorioSeguro(pastaAno)) return null;
        var busca = int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n.ToString(CultureInfo.InvariantCulture) : id;
        var candidatos = Filhas(pastaAno, "*" + busca + "*").Select(Interpretar).Where(p => Corresponde(p, id, ano)).ToList();
        if (candidatos.Count > 1 && nome != null)
            candidatos = candidatos.Where(p => NomeRequerente(p.Requerente) == nome).ToList();
        return candidatos.Count == 1 ? new DirectoryInfo(candidatos[0].Pasta) : null;
    }

    static Processo Interpretar(DirectoryInfo pasta)
    {
        // Processos.Interpretar recupera identificadores especiais de um arquivo auxiliar.
        // Para o IMAP basta comparar o próprio código que CriacaoProcesso usa no nome.
        if (!pasta.Name.Contains("PMVNI-ID-", StringComparison.OrdinalIgnoreCase))
            return Processos.Interpretar(pasta.FullName);
        var m = Regex.Match(pasta.Name, @"^(?:FINALIZADO\s*-\s*)?(PMVNI-ID-[A-F0-9]{64})\s*-\s*([0-9]{4})\s*-\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return m.Success
            ? new Processo(pasta.FullName, pasta.Name, null, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                m.Groups[3].Value) { Identificador = m.Groups[1].Value }
            : new Processo(pasta.FullName, pasta.Name, null, null, null);
    }

    static bool Corresponde(Processo processo, string id, string? ano) =>
        (ano == null || processo.Ano?.ToString(CultureInfo.InvariantCulture) == ano) &&
        (string.Equals(processo.Identificador, id, StringComparison.OrdinalIgnoreCase) ||
         int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && processo.Numero == n);

    static bool Ano(string nome) => nome.Length == 4 && nome.All(char.IsAsciiDigit) && nome[0] != '0';

    static string? NomeRequerente(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        try { return CriacaoProcesso.NomeRequerente(Regex.Replace(valor, @"[\p{Cc}\p{Cf}]", " ")); }
        catch (ArgumentException) { return null; }
    }

    static DirectoryInfo? Caminho(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho) || !Path.IsPathFullyQualified(caminho)) return null;
        try { return new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(caminho))); }
        catch (Exception e) when (Ilegivel(e)) { return null; }
    }

    static bool Ilegivel(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    static bool DiretorioSeguro(DirectoryInfo pasta)
    {
        try
        {
            return pasta.Exists && !pasta.Name.StartsWith('.') && pasta.Name == pasta.Name.Trim() &&
                !pasta.Name.Any(char.IsControl) && (pasta.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 &&
                ((pasta.Attributes & FileAttributes.ReparsePoint) == 0 || pasta.LinkTarget == null);
        }
        catch (Exception e) when (Ilegivel(e)) { return false; }
    }

    static DirectoryInfo[] Filhas(DirectoryInfo pasta, string padrao = "*")
    {
        try { return pasta.EnumerateDirectories(padrao).Where(DiretorioSeguro).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch (Exception e) when (Ilegivel(e)) { return []; }
    }
}
