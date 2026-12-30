using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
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
/// Cartões de assinatura compartilhados pelas identidades deste usuário do Windows.
/// </summary>
public static partial class CartoesInstitucionais
{
    // Deduplicar apenas a lista do seletor. O cofre mantém os PNGs originais para
    // reabrir rascunhos, padrões de outras contas e cópias anteriores à migração.
    internal static IEnumerable<CartaoInstitucional> ParaEscolha(IEnumerable<CartaoInstitucional> todos,
        CartaoInstitucional? emUso)
    {
        static string Chave(CartaoInstitucional c) => string.Join(" ", c.Nome.Normalize(NormalizationForm.FormC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        foreach (var grupo in todos.GroupBy(Chave, StringComparer.OrdinalIgnoreCase))
        {
            var atual = emUso?.Imagem is { } id ? grupo.FirstOrDefault(c => c.Imagem == id) : null;
            yield return atual ?? grupo.LastOrDefault(c => c.Importacao is null) ?? grupo.Last();
        }
    }

    internal static string RotuloParaEscolha(CartaoInstitucional? cartao, CartaoInstitucional? identidade, Conta conta)
    {
        if (cartao is null) return "Sem assinatura";
        if (ReferenceEquals(cartao, identidade))
        {
            // A conta identifica o provedor da identidade. Cartões PNG locais são
            // compartilhados por todas as contas, inclusive as que usam Gmail.
            var google = conta.Imap.Host.TrimEnd('.').ToLowerInvariant() is "imap.gmail.com" or "imap.googlemail.com";
            return (google ? "Google · " : "") + cartao.Nome + " · identidade";
        }
        return cartao.Nome + (cartao.Imagem != null ? " · cartão" : cartao.Pronto ? " · rascunho" : " · institucional");
    }

    const string Indice = "composicao/cartoes/v1";
    const int Maximo = 2 * 1024 * 1024;
    static readonly SemaphoreSlim Fila = new(1, 1);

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
