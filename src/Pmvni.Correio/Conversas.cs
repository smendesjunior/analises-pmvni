using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MimeKit;

namespace Pmvni.Correio;

public enum TipoEtiqueta { Categoria, Responsavel }
public sealed record ReferenciaEtiqueta(string ContaId, string Nome, string? CorGmail);
public sealed record Etiqueta(string ContaId, string Chave, string Nome, string Cor, TipoEtiqueta Tipo, int Ordem = 0)
{
    public bool MarcadorGmail { get; init; }
    public bool ImportadaImap { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public OrigemCorEtiqueta OrigemCor { get; init; }
    public string? OrdemOriginal { get; init; }
    public override string ToString() => Nome;

    // FLAGS no IMAP independe de caixa. X-GM-LABELS identifica caminhos completos.
    internal static StringComparer Comparador(bool gmail) => gmail ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    // FLAGS mistura palavras-chave do usuário com estados do cliente de e-mail.
    // Filtre só na apresentação. A sincronização preserva todos os valores originais.
    static readonly HashSet<string> EstadosImap = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Forwarded", "$MDNSent", "$Phishing", "$Junk", "$NotJunk", "$NonJunk",
        "Junk", "NotJunk", "NonJunk", "$MailFlagBit0", "$MailFlagBit1", "$MailFlagBit2"
    };

    internal static bool ChaveExibivel(string chave, bool gmail) =>
        !string.IsNullOrWhiteSpace(chave) && !chave.StartsWith('\\') && (gmail || !EstadosImap.Contains(chave));

    internal static string Folha(string nome) => nome[(nome.LastIndexOf('/') + 1)..].Trim();
    internal static string? Responsavel(string nome)
    {
        var folha = Folha(nome);
        int i = folha.IndexOfAny([' ', '\t']);
        if (i < 0 || folha[..i].ToUpperInvariant() is not ("PROCESSO" or "PROCESSOS")) return null;
        return folha[(i + 1)..].Trim() is { Length: > 0 } pessoa ? pessoa : null;
    }

    internal static bool MesmoNome(string a, string b) => CultureInfo.GetCultureInfo("pt-BR").CompareInfo
        .Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;

    // Algumas palavras-chave IMAP antigas representam octetos UTF-8 por =HH.
    // A chave continua literal em FLAGS, SEARCH, filtros, regras e preferências.
    static string NomeDaChave(string chave)
    {
        if (!chave.Contains('=') || !Transporte.CorreioMailKit.ChaveValida(chave, false)) return chave;
        Span<byte> bytes = stackalloc byte[chave.Length]; // ChaveValida limita a 1.024 caracteres ASCII.
        int n = 0;
        bool codificada = false;
        for (int i = 0; i < chave.Length; i++)
        {
            if (chave[i] != '=') { bytes[n++] = (byte)chave[i]; continue; }
            if (i + 2 >= chave.Length || !byte.TryParse(chave.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out var valor) || valor < 32 || valor == 127) return chave;
            // Não interpretar expressões comuns como prioridade=42 ou ano=2026.
            codificada |= valor >= 128 || valor == 32 && i > 0 && i + 3 < chave.Length &&
                chave.AsSpan(i + 3).IndexOfAnyExceptInRange('0', '9') >= 0;
            bytes[n++] = valor;
            i += 2;
        }
        if (!codificada || !System.Text.Unicode.Utf8.IsValid(bytes[..n])) return chave;
        var nome = Encoding.UTF8.GetString(bytes[..n]);
        foreach (var simbolo in nome.EnumerateRunes())
            if (simbolo == Rune.ReplacementChar || Rune.GetUnicodeCategory(simbolo) is UnicodeCategory.Control or
                UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) return chave;
        return string.IsNullOrWhiteSpace(nome) ? chave : nome;
    }

    // Alguns servidores reduzem o ASCII a minúsculas, mas os octetos de
    // letras acentuadas maiúsculas sobrevivem. Uma inicial maiúscula é normal.
    static bool CaixaMistaAntiga(string nome)
    {
        for (int i = 1; i < nome.Length; i++)
            if (nome[i] > 127 && char.IsUpper(nome[i]) && char.IsLower(nome[i - 1])) return true;
        return false;
    }

    // O antigo preenchimento azul só indica ausência de cor nas entradas
    // automáticas antigas. A mesma tonalidade escolhida pelo usuário vale sempre.
    bool SemCor => !PaletaEtiquetasEmail.Valida(Cor) || OrigemCor == OrigemCorEtiqueta.Anterior &&
        (ImportadaImap || MarcadorGmail) && Cor == "#537E9C";

    Etiqueta ComCor(bool gmail) => SemCor
        ? this with { Cor = PaletaEtiquetasEmail.Automatica(Chave, gmail), OrigemCor = OrigemCorEtiqueta.Automatica }
        : this;

    internal Etiqueta ParaExibicao(IEnumerable<Etiqueta> conhecidas, IEnumerable<ReferenciaEtiqueta>? referencias, bool gmail)
    {
        if (gmail || MarcadorGmail || !Chave.Contains('=') || !string.IsNullOrWhiteSpace(Nome) &&
            (!ImportadaImap || !string.Equals(Nome, Chave, StringComparison.OrdinalIgnoreCase))) return ComCor(gmail);
        var sugestao = Desconhecida(ContaId, Chave, conhecidas, referencias);
        bool usarCorSugerida = SemCor || OrigemCor == OrigemCorEtiqueta.Automatica;
        return sugestao.Nome == Chave ? ComCor(gmail) : this with
        {
            Nome = sugestao.Nome,
            Cor = usarCorSugerida ? sugestao.Cor : Cor,
            OrigemCor = usarCorSugerida ? sugestao.OrigemCor : OrigemCor,
            Tipo = Tipo == TipoEtiqueta.Responsavel ? Tipo : sugestao.Tipo
        };
    }

    public static Etiqueta Desconhecida(string conta, string chave, IEnumerable<Etiqueta>? conhecidas = null,
        IEnumerable<ReferenciaEtiqueta>? referencias = null, bool gmail = false)
    {
        // O caminho remoto nunca é substituído pela folha. Só um nome completo inequívoco
        // permite herdar a cor e a ordem de outra representação da mesma etiqueta.
        var locais = conhecidas?.Where(e => e.ContaId == conta);
        var nome = gmail ? chave : NomeDaChave(chave);
        if (nome != chave && locais?.FirstOrDefault(e => string.Equals(e.Chave, chave, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(e.Nome) && !string.Equals(e.Nome, chave, StringComparison.OrdinalIgnoreCase)) is { } registrada)
            return registrada.ComCor(gmail) with { Chave = chave };
        var correspondentes = locais?.Where(e => nome == chave ? e.Nome == chave : MesmoNome(e.Nome, nome)).Take(2).ToArray();
        if (correspondentes is [var unica]) return unica.ComCor(gmail) with { Chave = chave, ImportadaImap = false };
        string folha = Folha(nome);
        string? responsavel = Responsavel(nome);
        var referencia = referencias?.FirstOrDefault(r => r.ContaId == conta && MesmoNome(r.Nome, responsavel ?? folha));
        if (nome != chave && referencia != null && nome.EndsWith(responsavel ?? folha, StringComparison.Ordinal))
            nome = nome[..^(responsavel ?? folha).Length] + referencia.Nome;
        else if (nome != chave && referencia == null && responsavel != null && !nome.Contains('/') && CaixaMistaAntiga(responsavel))
            nome = nome.ToUpperInvariant();
        bool dono = responsavel != null || referencia != null || locais?.Any(e => e.Tipo == TipoEtiqueta.Responsavel &&
            MesmoNome(Responsavel(e.Nome) ?? Folha(e.Nome), folha)) == true;
        bool temCor = PaletaEtiquetasEmail.Valida(referencia?.CorGmail);
        return new(conta, chave, nome, temCor ? referencia!.CorGmail! : PaletaEtiquetasEmail.Automatica(chave, gmail),
            dono ? TipoEtiqueta.Responsavel : TipoEtiqueta.Categoria, int.MaxValue)
        {
            OrigemCor = temCor ? OrigemCorEtiqueta.Importada : OrigemCorEtiqueta.Automatica
        };
    }
}
public sealed record Marca(Etiqueta Etiqueta, bool Herdada)
{
    public string Dica => $"{Etiqueta.Nome} · {(Herdada ? "herdada da conversa" : "aplicada nesta mensagem")}";
}

public sealed record FiltroRapido(string Responsavel = "", bool NaoLidas = false, bool Estrela = false, bool ComAnexos = false)
{
    public FiltroRapido Selecionar(string chave, IEnumerable<Etiqueta> etiquetas) =>
        chave == "" || etiquetas.Any(e => e.Tipo == TipoEtiqueta.Responsavel && e.Chave == chave)
        ? this with { Responsavel = chave } : this;

    public bool Aceita(Cartao c) =>
        (!NaoLidas || !c.Mensagem.Lida) && (!Estrela || c.Mensagem.Estrela) &&
        (!ComAnexos || c.Mensagem.Anexos.Length != 0) &&
        (Responsavel == "" || c.Marcas.Any(m => m.Etiqueta.Tipo == TipoEtiqueta.Responsavel &&
            c.Mensagem.ComparadorEtiquetas.Equals(m.Etiqueta.Chave, Responsavel)));
}

public sealed record Cartao(Resumo Mensagem, IReadOnlyList<Resumo> Ocorrencias, IReadOnlyList<Marca> Marcas)
{
    // Só para apresentação. Uma cópia em Enviados identifica também os envios
    // de um alias antigo, mesmo quando a ocorrência exibida fica na Entrada.
    public bool Saida(Conta conta, string? pastaEnviados = null)
    {
        if (conta.Id != Mensagem.Chave.ContaId) return false;
        if (MailboxAddress.TryParse(Mensagem.De, out var de) && conta.Minha(de.Address)) return true;
        var enviados = conta.Pastas.GetValueOrDefault(FuncaoPasta.Enviados) ?? pastaEnviados;
        return !string.IsNullOrEmpty(enviados) && !enviados.Equals("INBOX", StringComparison.OrdinalIgnoreCase) &&
            Ocorrencias.Any(m => m.Chave.ContaId == conta.Id && m.Chave.Pasta == enviados);
    }
    public (int Numero, int Ano)? Processo => Revisao.AnexosDoCorreio.DoAssunto(Mensagem.Assunto);
}

public sealed record Conversa(string Id, IReadOnlyList<Cartao> Cartoes)
{
    // A mesma exclusão de pontes vale para preferências e respostas vistas posteriormente.
    internal IReadOnlySet<string>? IdsAmbiguos { get; init; }
    internal IEnumerable<string> Vinculos(Resumo mensagem) =>
        Conversas.Referencias(mensagem).Where(id => IdsAmbiguos?.Contains(id) != true);
    public Cartao Ultima => Cartoes[^1];
    public int NaoLidas => Cartoes.Count(c => !c.Mensagem.Lida);
    public bool Contem(Chave chave) => Cartoes.Any(c => c.Ocorrencias.Any(o => o.Chave == chave));

    // Enviados conserva o histórico de cada envio, inclusive respostas na mesma conversa.
    // Os cartões recuperados só para contextualizar as etiquetas não viram linhas.
    internal IEnumerable<Cartao> Linhas(IReadOnlySet<Chave> exibidas, FiltroRapido filtro, Pesquisa? pesquisa, bool enviados)
    {
        var aceitos = Cartoes.Where(m => exibidas.Contains(m.Mensagem.Chave) && filtro.Aceita(m) && (pesquisa?.Aceita(m) ?? true));
        return enviados || pesquisa != null ? aceitos : aceitos.TakeLast(1);
    }

    // Na pesquisa e em Enviados a situação de leitura e o clipe são da própria mensagem.
    internal (int NaoLidas, bool ComAnexos) Indicadores(Cartao alvo, bool porMensagem) =>
        porMensagem
            ? (alvo.Mensagem.Lida ? 0 : 1, alvo.Mensagem.Anexos.Length != 0)
            : (NaoLidas, Cartoes.Any(c => c.Mensagem.Anexos.Length != 0));
}

/// <summary>Agrupa por referências dentro da conta. Ausência de um ancestral não impede que duas
/// respostas se encontrem. IDs ambíguos não servem de ponte e não há busca por assunto.</summary>
public static class Conversas
{
    public static IReadOnlyList<Conversa> Agrupar(IEnumerable<Resumo> origem, IEnumerable<Etiqueta> etiquetas,
        Chave? preferida = null, IReadOnlySet<Chave>? visiveis = null, IEnumerable<ReferenciaEtiqueta>? referencias = null,
        bool preferirEntrada = false)
    {
        var catalogo = etiquetas.ToLookup(e => e.ContaId);
        var conversas = new List<Conversa>();
        foreach (var conta in origem.DistinctBy(r => r.Chave).GroupBy(r => r.Chave.ContaId))
        {
            var itens = conta.OrderBy(r => r.Data).ThenBy(r => r.Chave.Uid).ToArray();
            bool gmailDaConta = itens.Any(m => m.UsaMarcadoresGmail);
            var comparador = Etiqueta.Comparador(gmailDaConta);
            var porChave = catalogo[conta.Key].Where(e => !gmailDaConta || !e.ImportadaImap || e.MarcadorGmail)
                .DistinctBy(e => e.Chave, comparador).ToDictionary(e => e.Chave,
                    e => e.ParaExibicao(catalogo[conta.Key], referencias, gmailDaConta), comparador);
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            var gmail = new Dictionary<ulong, int>();
            var copias = new Dictionary<string, int>();
            var ambiguos = itens.Where(r => Id(r.MessageId) != "").GroupBy(r => Id(r.MessageId))
                .Where(g => g.DistinctBy(Identidade).Skip(1).Any()).Select(g => g.Key).ToHashSet();
            var pais = Enumerable.Range(0, itens.Length).ToArray();
            var threads = itens.Select(i => i.GmailThreadId).ToArray();
            int Raiz(int i)
            {
                while (pais[i] != i) i = pais[i] = pais[pais[i]];
                return i;
            }
            void Unir(int i, int j)
            {
                i = Raiz(i);
                j = Raiz(j);
                if (i == j || threads[i] != null && threads[j] != null && threads[i] != threads[j]) return;
                pais[j] = i;
                threads[i] ??= threads[j];
            }

            for (int i = 0; i < itens.Length; i++)
            {
                var m = itens[i];
                if (m.GmailThreadId is { } gm && !gmail.TryAdd(gm, i)) Unir(i, gmail[gm]);
                var chave = Identidade(m);
                if (!copias.TryAdd(chave, i)) Unir(i, copias[chave]);
                foreach (var id in Referencias(m))
                    if (!ambiguos.Contains(id) && !ids.TryAdd(id, i)) Unir(i, ids[id]);
            }

            foreach (var grupo in Enumerable.Range(0, itens.Length).GroupBy(Raiz))
            {
                var ocorrencias = grupo.Select(i => itens[i]).ToArray();
                var todas = ocorrencias.SelectMany(r => r.Etiquetas).Distinct(comparador)
                    .Where(chave => Etiqueta.ChaveExibivel(chave, gmailDaConta))
                    .Select(chave => porChave.TryGetValue(chave, out var e) ? e :
                        Etiqueta.Desconhecida(conta.Key, chave, porChave.Values, referencias, gmailDaConta))
                    .OrderByDescending(e => e.Tipo).ThenBy(e => e.Ordem).ThenBy(e => e.Nome).ToArray();
                var cartoes = new List<Cartao>();
                foreach (var mesmo in ocorrencias.GroupBy(Identidade))
                {
                    var varias = mesmo.OrderByDescending(r => visiveis?.Contains(r.Chave) ?? true)
                        .ThenByDescending(r => r.Chave == preferida)
                        .ThenByDescending(r => preferirEntrada && r.Chave.Pasta.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    var alvo = varias[0];
                    var explicitas = alvo.Etiquetas.ToHashSet(comparador);
                    var temDono = todas.Any(e => e.Tipo == TipoEtiqueta.Responsavel && explicitas.Contains(e.Chave));
                    var marcas = todas.Where(e => e.Tipo != TipoEtiqueta.Responsavel || !temDono || explicitas.Contains(e.Chave))
                        .Select(e => new Marca(e, !explicitas.Contains(e.Chave))).ToArray();
                    cartoes.Add(new(alvo, varias, marcas));
                }
                var primeira = ocorrencias[0];
                string baseId = threads[grupo.Key] is { } t ? "gm/" + t.ToString(CultureInfo.InvariantCulture) :
                    primeira.Referencias.Select(Id).FirstOrDefault(r => r.Length > 0 && !ambiguos.Contains(r)) ??
                    (Id(primeira.MessageId).Length > 0 && !ambiguos.Contains(Id(primeira.MessageId))
                        ? Id(primeira.MessageId) : Identidade(primeira));
                conversas.Add(new(ChaveLocal(conta.Key, baseId), cartoes)
                    { IdsAmbiguos = ambiguos.Count == 0 ? null : ambiguos });
            }
        }
        return conversas.OrderByDescending(c => c.Ultima.Mensagem.Data).ToArray();
    }

    internal static string Id(string? id) => id?.Trim().Trim('<', '>').Trim() ?? "";
    public static IEnumerable<string> Referencias(Resumo m) => m.Referencias.Append(m.EmRespostaA)
        .Append(m.MessageId).Select(Id).Where(id => id.Length is > 0 and <= 998 && !id.Any(char.IsControl)).Distinct();
    internal static string Impressao(Resumo m) => ChaveLocal(m.Chave.ContaId, Identidade(m));
    static string Identidade(Resumo m) => m.GmailMessageId is { } gm ? "g/" + gm :
        Id(m.MessageId) == "" ? $"u/{m.Chave.Pasta}/{m.Chave.UidValidity}/{m.Chave.Uid}" :
        $"m/{Id(m.MessageId)}\0{m.De}\0{m.Para}\0{m.Cc}\0{m.Data.UtcTicks}\0{m.Assunto}\0{m.Bytes}";
    public static string ChaveLocal(string conta, string id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{conta.Length}/{conta}/{id}")));
}
