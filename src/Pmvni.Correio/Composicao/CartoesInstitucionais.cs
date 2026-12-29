using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AngleSharp.Html.Parser;

namespace Pmvni.Correio.Composicao;

internal sealed record CartaoInstitucional(string Nome, string Descricao, string? Imagem = null, string? Html = null,
    string? Cid = null, bool Pronto = false)
{
    public string? Importacao { get; init; }
    internal AssinaturasDaIdentidade.Imagem[] Imagens { get; init; } = [];
    internal bool Pertence(string? cid) => cid != null && (cid == Cid || ArquivoDaMensagem.Referido(Html, cid));
    internal string Texto => Pronto ? Descricao : "Atenciosamente,\n" + Descricao;
    internal string CorpoHtml(string? cid) => Pronto ? Html ?? WebUtility.HtmlEncode(Descricao).ReplaceLineEndings("<br>") :
        "<div id=\"pmvni-institutional-signature\">Atenciosamente,<br>" +
        (cid != null
            ? $"<img src=\"cid:{WebUtility.HtmlEncode(cid)}\" alt=\"{WebUtility.HtmlEncode(Descricao.ReplaceLineEndings(" · "))}\" height=\"{AlturaCartao}\">"
            : Html ?? $"<div style=\"color:#17663A\"><strong>{WebUtility.HtmlEncode(Nome)}</strong><br>{WebUtility.HtmlEncode(Descricao.StartsWith(Nome + "\n", StringComparison.Ordinal) ? Descricao[(Nome.Length + 1)..] : Descricao).ReplaceLineEndings("<br>")}</div>") +
        "</div>";

    // 6,5 cm a 96 DIPs por polegada. O tamanho de exibição independe da densidade
    // de pixels do monitor e do PNG fornecido pelo analista.
    internal const int AlturaCartao = 246;

    internal static (int Largura, int Altura) Medida(int largura, int altura, double disponivel = 0)
    {
        double limite = disponivel > 0 ? Math.Min(disponivel, 4096) : 4096;
        double escala = Math.Min((double)AlturaCartao / altura, limite / largura);
        return (Math.Max(1, (int)Math.Round(largura * escala)), Math.Max(1, (int)Math.Round(altura * escala)));
    }

    internal string HtmlDaMensagem(List<ArquivoDaMensagem> arquivos)
    {
        var html = CorpoHtml(Cid);
        if (Cid == null || arquivos.Find(a => a.Cid == Cid) is not { } png ||
            CartoesInstitucionais.DimensoesPng(png) is not { } original) return html;

        // Ao reabrir um rascunho, o HTML já foi sanitizado e perdeu as medidas.
        // Recalcule-as pelo próprio PNG, somente no cartão indicado pelo CID.
        var (largura, altura) = Medida(original.Largura, original.Altura);
        using var doc = new HtmlParser().ParseDocument(html);
        foreach (var imagem in doc.QuerySelectorAll("img"))
        {
            if (imagem.GetAttribute("src") != "cid:" + Cid) continue;
            imagem.SetAttribute("width", largura.ToString(System.Globalization.CultureInfo.InvariantCulture));
            imagem.SetAttribute("height", altura.ToString(System.Globalization.CultureInfo.InvariantCulture));
            imagem.SetAttribute("style", $"display:block;width:{largura}px;max-width:100%;height:auto");
        }
        return doc.Body?.InnerHtml ?? html;
    }

    internal static CartaoInstitucional? DaIdentidade(Identidade identidade)
    {
        if (string.IsNullOrWhiteSpace(identidade.Assinatura)) return null;
        var assinatura = identidade.Assinatura.Trim();
        if (!AssinaturasDaIdentidade.Html(identidade))
            return new(identidade.Nome, assinatura, null, WebUtility.HtmlEncode(assinatura).ReplaceLineEndings("<br>"), Pronto: true);
        var dados = AssinaturasDaIdentidade.ParaMensagem(assinatura);
        var texto = HtmlSeguro.Texto(dados.Html);
        return new(identidade.Nome, texto.Length == 0 && dados.Imagens.Length > 0 ? identidade.Nome : texto,
            Html: dados.Html, Pronto: true) { Imagens = dados.Imagens };
    }
}

/// <summary>
/// Lê exclusivamente os recursos de assinatura do arquivo fornecido pela migração.
/// Não abre perfis, não instala extensões e não avalia scripts. A imagem só entra em memória
/// quando selecionada. Os dados são compartilhados pelas identidades deste usuário do Windows.
/// </summary>
public static partial class CartoesInstitucionais
{
    const string Indice = "composicao/cartoes/v1";
    const int Maximo = 2 * 1024 * 1024;
    static readonly SemaphoreSlim Fila = new(1, 1);

    public static async Task<int> ImportarAsync(CofreCorreio cofre, Stream xpi, CancellationToken ct = default,
        bool preservarExistentes = false)
    {
        using var pacote = new ZipArchive(xpi, ZipArchiveMode.Read, leaveOpen: true);
        var dados = new Dictionary<string, (string Nome, string Cargo)>(StringComparer.Ordinal);
        string[] rodape = [];
        if (pacote.GetEntry("api.js") is { Length: > 0 and <= Maximo } arquivo)
        {
            var texto = Encoding.UTF8.GetString(await LerEntradaAsync(arquivo, Maximo, ct).ConfigureAwait(false));
            int inicio = texto.IndexOf("function installInstitutionalSignatures(", StringComparison.Ordinal);
            if (inicio >= 0)
            {
                // Somente as duas listas literais de dados, com limites e sintaxe JSON.
                int lista = texto.IndexOf("const entries = [", inicio, StringComparison.Ordinal);
                if (lista > inicio)
                {
                    int a = texto.IndexOf('[', lista), b = texto.IndexOf("];", a, StringComparison.Ordinal);
                    if (b > a && b - a <= 16384)
                        try
                        {
                            foreach (var linha in JsonSerializer.Deserialize<string[][]>(texto[a..(b + 1)]) ?? [])
                                if (linha is [var nome, var cargo, var imagem] && Valido(nome) && Valido(cargo) && Valido(imagem))
                                    dados.TryAdd(imagem, (nome, cargo));
                        }
                        catch (JsonException) { /* Nomes dos arquivos como alternativa. */ }
                }
                int footer = texto.IndexOf("return [name, role,", inicio, StringComparison.Ordinal);
                if (footer > inicio)
                {
                    int a = footer + "return [name, role,".Length, b = texto.IndexOf("];", a, StringComparison.Ordinal);
                    if (b > a && b - a <= 2048)
                        try { rodape = [.. (JsonSerializer.Deserialize<string[]>("[" + texto[a..(b + 1)]) ?? []).Where(Valido)]; }
                        catch (JsonException) { /* Pode não haver rodapé textual nesta versão. */ }
                }
            }
        }

        int total = 0;
        foreach (var item in pacote.Entries.Where(e => e.FullName == "assinaturas/" + e.Name &&
            e.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && e.Length is > 0 and <= Maximo).Take(64))
        {
            ct.ThrowIfCancellationRequested();
            var nome = Path.GetFileNameWithoutExtension(item.Name).TrimStart('0','1','2','3','4','5','6','7','8','9','_').Replace('_',' ');
            string cargo = "";
            if (dados.TryGetValue(item.Name, out var registro)) (nome, cargo) = registro;
            if (!Valido(nome)) continue;
            var bytes = await LerEntradaAsync(item, Maximo, ct).ConfigureAwait(false);
            if (!PngValido(bytes)) continue;
            var detalhes = string.Join('\n', new[] { nome, cargo }.Concat(rodape).Where(Valido));
            await GuardarAsync(cofre, nome, detalhes, bytes, ct, preservarExistentes).ConfigureAwait(false);
            total++;
        }
        return total;

        static bool Valido(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 256 && !s.Any(char.IsControl);
    }

    internal static async Task<CartaoInstitucional> GuardarAsync(CofreCorreio cofre, string nome, string detalhes,
        byte[] png, CancellationToken ct, bool preservarExistentes = false)
    {
        if (!PngValido(png)) throw new AvisoComposicao("Escolha um cartão PNG de até 2 MiB e 4096 × 4096 pixels.");
        if (string.IsNullOrWhiteSpace(nome) || nome.Length > 256 || nome.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(detalhes) || detalhes.Length > 4096)
            throw new AvisoComposicao("Informe o nome do analista e o texto alternativo do cartão.");
        var id = Indice + "/" + Convert.ToHexString(SHA256.HashData(png));
        var novo = new CartaoInstitucional(nome.Trim(), detalhes.Trim(), id);
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var lista = (await ListarAsync(cofre, ct).ConfigureAwait(false)).ToList();
            var i = lista.FindIndex(c => c.Imagem == id);
            if (i >= 0 && preservarExistentes && cofre.Existe(id)) return lista[i];
            if (i >= 0) lista[i] = novo;
            else lista.Add(novo);
            await cofre.GravarAsync(id, png, ct).ConfigureAwait(false);
            await cofre.GravarAsync(Indice, lista, ct).ConfigureAwait(false);
            return novo;
        }
        finally { Fila.Release(); }
    }

    internal static async Task<CartaoInstitucional[]> ListarAsync(CofreCorreio cofre, CancellationToken ct) =>
        await cofre.LerAsync<CartaoInstitucional[]>(Indice, ct).ConfigureAwait(false) ?? [];

    internal static async Task<ArquivoDaMensagem?> AbrirAsync(CofreCorreio cofre, CartaoInstitucional cartao, CancellationToken ct)
    {
        if (cartao.Imagem == null) return null;
        if (!cartao.Imagem.StartsWith(Indice + "/", StringComparison.Ordinal) ||
            await cofre.LerAsync<byte[]>(cartao.Imagem, ct).ConfigureAwait(false) is not { } bytes || !PngValido(bytes))
            throw new AvisoComposicao("O cartão não está disponível. Escolha outra assinatura.");
        using var origem = new MemoryStream(bytes, writable: false);
        return await ArquivoDaMensagem.CopiarAsync(cofre, origem, "assinatura.png", "image/png",
            ArquivoDaMensagem.NovoCid(), null, ct).ConfigureAwait(false);
    }

    internal static (int Largura, int Altura)? DimensoesPng(ArquivoDaMensagem arquivo)
    {
        if (arquivo.Tipo != "image/png" || arquivo.Tamanho is < 33 or > Maximo) return null;
        Span<byte> cabecalho = stackalloc byte[33];
        using var fluxo = arquivo.AbrirLeitura();
        fluxo.ReadExactly(cabecalho);
        if (!PngValido(cabecalho)) return null;
        return (BinaryPrimitives.ReadInt32BigEndian(cabecalho[16..]), BinaryPrimitives.ReadInt32BigEndian(cabecalho[20..]));
    }

    static bool PngValido(ReadOnlySpan<byte> imagem) => imagem.Length is >= 33 and <= Maximo &&
        imagem[..8].SequenceEqual((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) &&
        imagem[12..16].SequenceEqual("IHDR"u8) &&
        BinaryPrimitives.ReadUInt32BigEndian(imagem[16..]) is > 0 and <= 4096 &&
        BinaryPrimitives.ReadUInt32BigEndian(imagem[20..]) is > 0 and <= 4096;
}
