using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pmvni.Correio.Composicao;

public static partial class CartoesInstitucionais
{
    sealed record DadosCartao(string Arquivo, string Nome, string Cargo);
    sealed record Pacote(int Versao, DadosCartao[] Cartoes, string[] Rodape);
    static readonly JsonSerializerOptions OpcoesPacote = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 5
    };

    /// <summary>Importa somente a lista de assinaturas e os PNG do pacote de dados. Retorna o número
    /// de cartões novos. Uma imagem já cadastrada conserva o nome e a descrição escolhidos pelo usuário.</summary>
    public static async Task<int> ImportarPacoteAsync(CofreCorreio cofre, Stream arquivo, CancellationToken ct)
    {
        static InvalidDataException Invalido() => new("Escolha o arquivo assinaturas.zip de dados do kit.");
        static bool Texto(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 256 && !s.Any(char.IsControl);
        if (!arquivo.CanSeek || arquivo.Length is <= 0 or > 32 * 1024 * 1024) throw Invalido();
        using var zip = new ZipArchive(arquivo, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count is < 2 or > 65 ||
            zip.Entries.DistinctBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count ||
            zip.GetEntry("assinaturas.json") is not { } indice) throw Invalido();
        Pacote? dados;
        try
        {
            var texto = await LerEntradaAsync(indice, 64 * 1024, ct).ConfigureAwait(false);
            dados = JsonSerializer.Deserialize<Pacote>(texto, OpcoesPacote);
        }
        catch (JsonException) { throw Invalido(); }
        if (dados is not { Versao: 1, Cartoes.Length: > 0 and <= 64, Rodape.Length: <= 12 } ||
            dados.Cartoes.Length != zip.Entries.Count - 1 || !dados.Rodape.All(Texto)) throw Invalido();
        var novos = new List<CartaoInstitucional>();
        var arquivos = new HashSet<string>(StringComparer.Ordinal);
        long tamanho = 0;
        foreach (var item in dados.Cartoes)
        {
            ct.ThrowIfCancellationRequested();
            if (item is not { Arquivo.Length: 6 } || !char.IsAsciiDigit(item.Arquivo[0]) ||
                !char.IsAsciiDigit(item.Arquivo[1]) || item.Arquivo[2..] != ".png" || !arquivos.Add(item.Arquivo) ||
                !Texto(item.Nome) || !Texto(item.Cargo) ||
                zip.GetEntry("assinaturas/" + item.Arquivo) is not { } entrada ||
                (tamanho += entrada.Length) > 32 * 1024 * 1024) throw Invalido();
            var png = await LerEntradaAsync(entrada, Maximo, ct).ConfigureAwait(false);
            if (!PngValido(png)) throw Invalido();
            string id = Indice + "/" + Convert.ToHexString(SHA256.HashData(png));
            if (novos.Any(i => i.Imagem == id)) throw Invalido();
            string descricao = string.Join('\n', new[] { item.Nome, item.Cargo }.Concat(dados.Rodape));
            novos.Add(new(item.Nome.Trim(), descricao.Trim(), id));
            // Cada imagem é protegida separadamente. A lista só muda após a última validação.
            await cofre.GravarAsync(id, png, ct).ConfigureAwait(false);
        }
        return await AcrescentarAsync(cofre, novos, ct).ConfigureAwait(false);
    }

    internal static async Task<byte[]> LerEntradaAsync(ZipArchiveEntry entrada, int maximo, CancellationToken ct)
    {
        if (entrada.Length <= 0 || entrada.Length > maximo) throw new InvalidDataException("Recurso fora do limite.");
        var dados = new byte[(int)entrada.Length];
        await using var leitura = entrada.Open();
        try { await leitura.ReadExactlyAsync(dados, ct).ConfigureAwait(false); }
        catch (EndOfStreamException) { throw new InvalidDataException("Recurso incompleto."); }
        if (await leitura.ReadAsync(new byte[1], ct).ConfigureAwait(false) != 0)
            throw new InvalidDataException("O tamanho do recurso não confere.");
        return dados;
    }

    static async Task<int> AcrescentarAsync(CofreCorreio destino, IEnumerable<CartaoInstitucional> novos, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var atuais = (await ListarAsync(destino, ct).ConfigureAwait(false)).ToList();
            int antes = atuais.Count;
            foreach (var cartao in novos)
                if (!atuais.Any(c => c.Imagem == cartao.Imagem)) atuais.Add(cartao);
            if (atuais.Count != antes) await destino.GravarAsync(Indice, atuais, ct).ConfigureAwait(false);
            return atuais.Count - antes;
        }
        finally { Fila.Release(); }
    }

    internal static async Task IncluirDaMigracaoAsync(CofreCorreio destino, CofreCorreio etapa, string nome, CancellationToken ct)
    {
        var itens = await ListarAsync(etapa, ct).ConfigureAwait(false);
        foreach (var item in itens)
        {
            if (item.Imagem is not { } id || !id.StartsWith(Indice + "/", StringComparison.Ordinal) ||
                await etapa.LerAsync<byte[]>(id, ct).ConfigureAwait(false) is not { } png ||
                !PngValido(png) || id != Indice + "/" + Convert.ToHexString(SHA256.HashData(png)))
                throw new InvalidDataException("Uma assinatura institucional não confere com a cópia da migração.");
            await destino.GravarAsync(id, png, ct).ConfigureAwait(false);
        }
        await AcrescentarAsync(destino, itens.Select(c => c with { Importacao = nome }), ct).ConfigureAwait(false);
    }

    internal static async Task ReverterMigracaoAsync(CofreCorreio cofre, string nome, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var cartoes = await ListarAsync(cofre, ct).ConfigureAwait(false);
            // GuardarAsync cria uma nova inscrição ao editar o cartão. Preservar tanto essas
            // revisões quanto as imagens protegidas que já foram usadas em mensagens ou rascunhos.
            if (cartoes.Any(c => c.Importacao == nome))
                await cofre.GravarAsync(Indice, cartoes.Where(c => c.Importacao != nome).ToArray(), ct).ConfigureAwait(false);
        }
        finally { Fila.Release(); }
    }
}
