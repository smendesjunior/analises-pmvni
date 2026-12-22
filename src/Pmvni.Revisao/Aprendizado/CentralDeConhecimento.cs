using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

public sealed record OrientacaoDoAnalista(string Id, string Tema, string Motivo, string Texto, int Versao,
    DateTimeOffset CriadaEm, string Estado, DateTimeOffset? DecididaEm = null)
{
    [JsonIgnore] public bool Ativa => Estado == "aprovada";
    [JsonIgnore] public bool Pendente => Estado == "pendente";
}

/// <summary>Uma proposta e uma orientação em vigor por assunto. Não grava no relatório, no kit ou no texto da norma.</summary>
public static partial class CentralDeConhecimento
{
    sealed record Registro(int Esquema, List<OrientacaoDoAnalista> Orientacoes);
    static readonly Lock Trava = new();
    static readonly JsonSerializerOptions Estrito = new() { AllowDuplicateProperties = false };
    public const int Limite = 220;
    public const int PorGrupo = 2;
    public static IReadOnlyDictionary<string, string> Motivos { get; } = new Dictionary<string, string>
    {
        ["leitura"] = "Interpretação do desenho",
        ["omissao"] = "Verificação omitida",
        ["exigencia"] = "Exigência indevida",
        ["norma"] = "Aplicação da legislação",
        ["calculo"] = "Cálculo e unidades",
        ["evidencia"] = "Fonte ou evidência",
        ["redacao"] = "Redação da providência",
        ["reanalise"] = "Correção ou alteração na revisão"
    };

    static string Caminho(string raiz)
    {
        var caminho = Path.Combine(raiz, ArmazemDeVereditos.NomeDaPasta, "orientacoes.json");
        ArmazemDeVereditos.ConferirPasta(raiz, caminho);
        return caminho;
    }

    // O lock de memória só serializa janelas da mesma instância. Protege a leitura e a troca entre processos.
    static FileStream Reservar(string raiz)
    {
        var arquivo = Path.ChangeExtension(Caminho(raiz), ".lock");
        ArmazemDeVereditos.ConferirPasta(raiz, arquivo);
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        try { return new FileStream(arquivo, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33)
        {
            throw new InvalidOperationException("Outra janela está atualizando as orientações. Confira a lista e tente novamente.", e);
        }
    }

    [GeneratedRegex(@"[\p{C}\p{Zl}\p{Zp}<>@§/\\{}\[\]\x60«»]|www\.|https?:|\b(ignor(?:e|ar)|desconsider(?:e|ar)|pul(?:e|ar)|dispens(?:e|ar)|aprov(?:e|ar)|reprov(?:e|ar)|execut(?:e|ar)|prompt|sistema operacional|instruções anteriores|powershell|cmd|curl|bash)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Inadequada();

    public static string? Validar(string? tema, string? motivo, string? texto, IReadOnlyList<string>? termosDoProcesso = null)
    {
        if (TemasDaAnalise.GrupoDoId(tema) is null || motivo is null || !Motivos.ContainsKey(motivo))
            return "Escolha um assunto e o motivo da revisão.";
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > Limite || Compactar(texto).Length < 12)
            return $"Use de 12 a {Limite} caracteres para descrever como conferir.";
        if (Inadequada().IsMatch(texto) || !texto.IsNormalized(NormalizationForm.FormC) ||
            DadosSensiveis.Tem(Compactar(texto), termosDoProcesso))
            return "Use uma única frase geral, sem identificação, endereço, links, comandos ou decisões automáticas.";
        return null;
    }

    static string Compactar(string texto) => string.Join(" ", texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static List<OrientacaoDoAnalista> Carregar(string raiz)
    {
        var caminho = Caminho(raiz);
        if (!File.Exists(caminho)) return [];
        if (new FileInfo(caminho).Length > 2_000_000) throw new InvalidDataException("Arquivo de orientações acima do limite.");
        var registro = JsonSerializer.Deserialize<Registro>(File.ReadAllBytes(caminho), Estrito);
        if (registro is not { Esquema: 1, Orientacoes: { } lista } ||
            lista.Any(o => o is null || !Guid.TryParseExact(o.Id, "N", out _) || o.Versao is < 1 or > 100000 ||
                o.Estado is not ("aprovada" or "pendente" or "recusada" or "suspensa" or "substituída") ||
                o.Pendente != (o.DecididaEm is null) || Validar(o.Tema, o.Motivo, o.Texto) is not null) ||
            lista.Select(o => o.Id).Distinct().Count() != lista.Count ||
            lista.GroupBy(o => (o.Tema, o.Versao)).Any(g => g.Count() > 1) ||
            lista.GroupBy(o => o.Tema).Any(g => g.Count(o => o.Ativa) > 1 || g.Count(o => o.Pendente) > 1) ||
            lista.Where(o => o.Ativa).GroupBy(o => TemasDaAnalise.GrupoDoId(o.Tema)).Any(g => g.Count() > PorGrupo))
            throw new InvalidDataException("O registro de orientações está inconsistente.");
        return lista;
    }

    public static IReadOnlyList<OrientacaoDoAnalista> Ler(string raiz)
    {
        lock (Trava) return Carregar(raiz);
    }

    static void Gravar(string raiz, List<OrientacaoDoAnalista> lista)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Registro(1, lista));
        if (bytes.Length > 2_000_000) throw new InvalidOperationException("O histórico de orientações atingiu o limite de armazenamento.");
        var arquivo = Caminho(raiz);
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        ArmazemDeVereditos.EscreverTrocando(arquivo, bytes);
    }

    public static OrientacaoDoAnalista Propor(string raiz, string tema, string motivo, string texto, DateTimeOffset agora,
        IReadOnlyList<string>? termosDoProcesso = null)
    {
        if (Validar(tema, motivo, texto, termosDoProcesso) is { } erro) throw new ArgumentException(erro);
        texto = Compactar(texto);
        lock (Trava)
        {
            using var reserva = Reservar(raiz);
            var lista = Carregar(raiz);
            var assunto = lista.Where(o => o.Tema == tema).ToList();
            if (assunto.Any(o => o.Pendente)) throw new InvalidOperationException("Já existe uma proposta para esse assunto. Revise-a na Central de conhecimento.");
            if (assunto.Any(o => o.Ativa && string.Equals(o.Texto, texto, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Esta orientação já está em vigor.");
            if (assunto.Any(o => o.Versao >= 100000))
                throw new InvalidOperationException("O assunto atingiu o limite de versões.");
            var nova = new OrientacaoDoAnalista(Guid.NewGuid().ToString("N"), tema, motivo, texto,
                assunto.Count == 0 ? 1 : assunto.Max(o => o.Versao) + 1, agora, "pendente");
            lista.Add(nova);
            Gravar(raiz, lista);
            return nova;
        }
    }

    public static void Decidir(string raiz, OrientacaoDoAnalista exibida, bool aprovar, DateTimeOffset agora)
    {
        ArgumentNullException.ThrowIfNull(exibida);
        lock (Trava)
        {
            using var reserva = Reservar(raiz);
            var lista = Carregar(raiz);
            var indice = lista.IndexOf(exibida);
            if (indice < 0 || !(lista[indice].Pendente || !aprovar && lista[indice].Ativa))
                throw new InvalidOperationException("A proposta mudou. Confira novamente a lista de orientações.");
            var item = lista[indice];
            if (aprovar)
            {
                var grupo = TemasDaAnalise.GrupoDoId(item.Tema);
                if (lista.Count(o => o.Ativa && o.Tema != item.Tema && TemasDaAnalise.GrupoDoId(o.Tema) == grupo) >= PorGrupo)
                    throw new InvalidOperationException($"O grupo {grupo} já tem {PorGrupo} orientações em uso. Suspenda uma antes de aprovar outra.");
                var anterior = lista.FindIndex(o => o.Ativa && o.Tema == item.Tema);
                if (anterior >= 0) lista[anterior] = lista[anterior] with { Estado = "substituída" };
            }
            lista[indice] = item with { Estado = aprovar ? "aprovada" : item.Ativa ? "suspensa" : "recusada", DecididaEm = agora };
            Gravar(raiz, lista);
        }
    }

    internal static void Apagar(string raiz)
    {
        lock (Trava)
        {
            if (!Directory.Exists(Path.GetDirectoryName(Caminho(raiz)))) return;
            using var reserva = Reservar(raiz);
            try { File.Delete(Caminho(raiz)); }
            catch (DirectoryNotFoundException) { }
        }
    }
}
