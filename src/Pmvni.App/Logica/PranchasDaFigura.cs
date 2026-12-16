using System.Security.Cryptography;

namespace Pmvni.App;

/// <summary>As opções do menu da prancha na janela da figura (docs/esbocos-janela/5-figura.png): a prancha sugerida de cada PDF do
/// processo (<see cref="RecortePrancha.SugerirPrancha"/>) e as pranchas já usadas nas figuras, sem repetição e em ordem natural
/// ("ARQ 2" antes de "ARQ 10"). O menu é editável: uma prancha fora da lista ainda pode ser digitada.</summary>
public static class PranchasDaFigura
{
    static readonly Comparer<string> Natural = Comparer<string>.Create(OrganizacaoArquivos.CompararNatural);

    public static IReadOnlyList<string> Opcoes(string? pmvrel, IEnumerable<string?> pranchasExistentes)
    {
        var doProcesso = string.IsNullOrWhiteSpace(pmvrel) ? [] : RecortePrancha.PdfsDoProcesso(pmvrel).Select(RecortePrancha.SugerirPrancha);
        return doProcesso.Concat(pranchasExistentes)
            .Select(x => x?.Trim() ?? "")
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(Natural)
            .ToList();
    }

    /// <summary>Prepara também os rótulos fora da interface. Localizar a raiz pode consultar várias pastas da rede.</summary>
    internal static IReadOnlyList<(string Caminho, string Rotulo)> Arquivos(string? relatorio)
    {
        if (string.IsNullOrWhiteSpace(relatorio)) return [];
        var caminhos = RecortePrancha.PdfsDoProcesso(relatorio);
        if (caminhos.Count == 0) return [];
        var raiz = RecortePrancha.PastaDoProcesso(relatorio);
        return caminhos.Select(c => (c, Path.GetRelativePath(raiz, c))).ToList();
    }
}

/// <summary>Uma leitura por PDF aberto. A inserção pode repetir a tentativa depois de uma falha de rede.</summary>
internal sealed class HashPrancha(string caminho) : IAsyncDisposable
{
    readonly CancellationTokenSource cancelar = new();
    Task<string>? tarefa;

    internal Task<string> ObterAsync()
    {
        var token = cancelar.Token;
        if (tarefa is null or { IsFaulted: true })
            tarefa = Task.Run(async () =>
            {
                await using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                return Convert.ToHexStringLower(await SHA256.HashDataAsync(f, token));
            }, token);
        return tarefa;
    }

    public async ValueTask DisposeAsync()
    {
        cancelar.Cancel();
        try
        {
            if (tarefa is not null) await tarefa.ConfigureAwait(false);
        }
        catch (Exception) when (tarefa is { IsCanceled: true } or { IsFaulted: true })
        {
            // O PDF foi trocado ou fechado. Uma falha na leitura antecipada só interessa se houver inserção.
        }
        finally { cancelar.Dispose(); }
    }
}

/// <summary>Zoom e deslocamentos em pixels do ScrollViewer para centralizar a página ou o recorte selecionado.</summary>
internal static class VistaPrancha
{
    internal static (float Zoom, double Horizontal, double Vertical) Enquadrar(
        double largura, double altura, double vistaL, double vistaA, float minimo, float maximo,
        double x, double y, double w, double h)
    {
        var z = Math.Clamp((float)(.96 * Math.Min(vistaL / w, vistaA / h)), minimo, maximo);
        double Deslocar(double centro, double pagina, double vista) =>
            Math.Clamp(centro * z - vista / 2, 0, Math.Max(0, pagina * z - vista));
        return (z, Deslocar(x + w / 2, largura, vistaL), Deslocar(y + h / 2, altura, vistaA));
    }
}
