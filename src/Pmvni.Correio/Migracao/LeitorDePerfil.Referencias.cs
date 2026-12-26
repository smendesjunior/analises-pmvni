using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Migracao;

internal sealed partial class LeitorDePerfil
{
    readonly List<ReferenciaEtiqueta> referencias = [];

    // Somente três literais JSON da rotina que definia a apresentação das etiquetas.
    // Não interpretar expressões JavaScript, importar mensagens do cache nem criar rótulos remotos.
    internal async Task LerReferenciasAsync(Stream arquivo, CancellationToken ct)
    {
        using var pacote = new ZipArchive(arquivo, ZipArchiveMode.Read, leaveOpen: true);
        if (pacote.GetEntry("api.js") is not { Length: > 0 and <= 2 * 1024 * 1024 } api) return;
        var bytes = await CartoesInstitucionais.LerEntradaAsync(api, 2 * 1024 * 1024, ct).ConfigureAwait(false);
        string codigo = Encoding.UTF8.GetString(bytes);
        int inicio = codigo.IndexOf("function inboxLabelList(", StringComparison.Ordinal);
        if (inicio < 0) return;
        string bloco = codigo.Substring(inicio, Math.Min(codigo.Length - inicio, 16 * 1024));
        int fim = bloco.IndexOf("function inboxMessageLabels(", StringComparison.Ordinal);
        if (fim > 0) bloco = bloco[..fim];

        T? Literal<T>(string de, string ate)
        {
            int i = bloco.IndexOf(de, StringComparison.Ordinal);
            if (i < 0) return default;
            i += de.Length;
            int j = bloco.IndexOf(ate, i, StringComparison.Ordinal);
            if (j <= i || j - i > 4096) return default;
            try { return JsonSerializer.Deserialize<T>(bloco[i..j]); }
            catch (JsonException) { return default; }
        }

        var nomes = Literal<string[]>("test(leaf) || ", ".includes(ownerName)");
        var cores = Literal<Dictionary<string, string>>("const knownColors = ", ";");
        var usuario = Literal<string>("toLowerCase() === ", " ? knownColors[label.ownerName]");
        if (nomes is not { Length: > 0 and <= 128 })
        {
            Avisar("O complemento usa um formato de responsáveis diferente. Confira os tipos das etiquetas.");
            return;
        }
        foreach (var conta in contas)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var nome in nomes.Distinct(Igual))
            {
                if (string.IsNullOrWhiteSpace(nome) || nome.Length > 128 || nome.Any(char.IsControl) || nome.Contains('/')) continue;
                string? cor = null;
                if (cores != null && Igual.Equals(conta.Imap.Usuario, usuario) && cores.TryGetValue(nome, out var c) &&
                    c is { Length: 7 } && c[0] == '#' && c[1..].All(Uri.IsHexDigit)) cor = c;
                referencias.Add(new(conta.Id, nome.Trim(), cor));
            }
        }
        for (int i = 0; i < etiquetas.Count; i++)
        {
            var atual = etiquetas[i];
            if (atual.Tipo == TipoEtiqueta.Responsavel) continue;
            string folha = Etiqueta.Folha(atual.Nome);
            if (referencias.Any(r => r.ContaId == atual.ContaId && Etiqueta.MesmoNome(r.Nome, folha)))
                etiquetas[i] = atual with { Tipo = TipoEtiqueta.Responsavel };
        }
    }
}
