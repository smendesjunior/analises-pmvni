using System.Globalization;
using System.Text;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio;

public sealed record PastaDeAnalista(PastaRemota Pasta, Etiqueta Etiqueta);

public static class PastasDeAnalistas
{
    /// <summary>Recebe o LIST completo da sessão da conta, inclusive pastas ocultas e
    /// não inscritas. A seleção não substitui a nova verificação do servidor antes do MOVE.</summary>
    public static IReadOnlyList<PastaDeAnalista> Identificar(Preferencias opcoes, Conta conta,
        IReadOnlyList<PastaRemota> pastas, IEnumerable<Etiqueta> catalogo)
    {
        if (!conta.Ativa || string.IsNullOrWhiteSpace(conta.Id) ||
            opcoes.Contas.Where(c => c.Id == conta.Id).Take(2).ToArray() is not [var atual] ||
            !atual.Ativa || atual.Imap != conta.Imap ||
            !atual.Endereco.Equals(conta.Endereco, StringComparison.OrdinalIgnoreCase) ||
            opcoes.UsaMarcadoresGmail(conta.Id) || pastas.Any(p => p.Gmail) ||
            conta.Imap.Host.TrimEnd('.').ToLowerInvariant() is "imap.gmail.com" or "imap.googlemail.com")
            return [];

        var chaves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var repetidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Catalogo elimina por chave. Conferir a origem antes de confiar na
        // primeira representação de duas definições locais conflitantes.
        foreach (var local in opcoes.Etiquetas)
            if (local.ContaId == conta.Id && !chaves.Add(local.Chave)) repetidas.Add(local.Chave);
        chaves.Clear();
        var etiquetas = new Dictionary<string, Etiqueta?>(StringComparer.OrdinalIgnoreCase);
        foreach (var etiqueta in catalogo)
        {
            if (etiqueta.ContaId != conta.Id || etiqueta.MarcadorGmail ||
                !CorreioMailKit.ChaveDeUsuario(etiqueta.Chave)) continue;
            if (!chaves.Add(etiqueta.Chave)) repetidas.Add(etiqueta.Chave);
            if (etiqueta.Tipo != TipoEtiqueta.Responsavel) continue;
            var nome = NomeAnalista(etiqueta.Nome, exigirPrefixo: false);
            if (nome != null && !etiquetas.TryAdd(nome, etiqueta)) etiquetas[nome] = null;
        }
        if (etiquetas.Count == 0) return [];

        // Um vínculo continua valendo com a regra pausada ou com a pasta de
        // destino ausente do LIST. Proteger também os ancestrais desse destino.
        var protegidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var separadores = pastas.Select(p => p.Delimitador).Distinct().ToArray();
        var nomes = pastas.Select(p => p.Nome).ToHashSet(StringComparer.OrdinalIgnoreCase)
            .GetAlternateLookup<ReadOnlySpan<char>>();
        void Proteger(string caminho, bool incluirPasta)
        {
            if (incluirPasta) protegidas.Add(caminho);
            foreach (var separador in separadores)
                for (int i = caminho.IndexOf(separador); i >= 0; i = caminho.IndexOf(separador, i + 1))
                    if (nomes.TryGetValue(caminho.AsSpan(0, i), out var pai)) protegidas.Add(pai);
        }
        foreach (var pasta in pastas) Proteger(pasta.Nome, false);
        foreach (var destino in atual.Pastas.Values.Concat(conta.Pastas.Values)
            .Concat(opcoes.VinculosIdentidades.Where(v => v.ContaId == conta.Id).SelectMany(v => v.Pastas.Values))
            .Concat(opcoes.Regras.Where(r => r.ContaId == conta.Id).Select(r => r.Pasta).OfType<string>()))
            Proteger(destino, true);

        // Um homônimo continua ambíguo se apenas uma das pastas estiver inscrita.
        var unicas = new Dictionary<string, PastaDeAnalista?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pasta in pastas)
        {
            var nome = AnalistaDaPasta(pasta);
            if (nome == null || !etiquetas.TryGetValue(nome, out var etiqueta) ||
                etiqueta == null || repetidas.Contains(etiqueta.Chave)) continue;
            if (pasta.Compartilhada || !pasta.Assinada || !pasta.Selecionavel ||
                pasta.Funcao != FuncaoPasta.Comum || protegidas.Contains(pasta.Nome) ||
                !unicas.TryAdd(nome, new(pasta, etiqueta))) unicas[nome] = null;
        }
        return unicas.Values.OfType<PastaDeAnalista>().ToArray();
    }

    internal static string? AnalistaDaPasta(PastaRemota pasta)
    {
        char separador = pasta.Delimitador;
        string prefixo = pasta.PrefixoRaiz;
        if (char.IsControl(separador) || pasta.Nome.Any(char.IsControl) ||
            pasta.Nome.IndexOfAny(['*', '%']) >= 0 ||
            prefixo.Length != 0 && !prefixo.EndsWith(separador)) return null;
        int i = pasta.Nome.LastIndexOf(separador);
        var pai = pasta.Nome[..(i + 1)];
        if (pai != prefixo && (prefixo.Length != 0 || pai != "INBOX" + separador)) return null;
        return NomeAnalista(pasta.Nome[(i + 1)..], exigirPrefixo: true);
    }

    static string? NomeAnalista(string nome, bool exigirPrefixo)
    {
        // Reutilizar o decodificador estrito de palavras-chave antigas. Os
        // identificadores IMAP devolvidos ao chamador permanecem os originais.
        if (nome.Contains('=')) nome = Etiqueta.Desconhecida("", nome).Nome;
        if (nome.Length == 0 || nome != nome.Trim() || nome.Contains("  ", StringComparison.Ordinal) || nome.Any(c =>
            !(char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '’' or '.' ||
              char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark))) return null;
        string? responsavel = Etiqueta.Responsavel(nome);
        if (responsavel == null && exigirPrefixo) return null;
        var pessoa = responsavel ?? nome;
        if (!pessoa.Any(char.IsLetter)) return null;
        var semAcentos = new StringBuilder(pessoa.Length);
        foreach (var c in pessoa.Normalize(NormalizationForm.FormD))
            if (char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) semAcentos.Append(c);
        return semAcentos.ToString();
    }
}
