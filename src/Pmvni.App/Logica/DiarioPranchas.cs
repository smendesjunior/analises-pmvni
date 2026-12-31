using System.Text.Json;

namespace Pmvni.App;

/// <summary>Uma troca sem confirmação durável deve ser desfeita. Depois da confirmação,
/// a recuperação apenas remove temporários e backups da emissão concluída.</summary>
internal sealed class DiarioPranchas(string pasta)
{
    internal sealed record Item(string Destino, string Id, string? Anterior, string Novo);

    readonly string nome = Path.Combine(pasta, $".PMVNI-{Guid.NewGuid():N}.LOTE");
    internal static FileStream Travar(string pasta) => new(Path.Combine(pasta, ".PMVNI-APROVACAO.LCK"),
        FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

    internal void Registrar(IEnumerable<Item> itens)
    {
        var novo = nome + ".NOVO";
        using (var arquivo = new FileStream(novo, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(arquivo, itens);
            arquivo.Flush(true);
        }
        File.Move(novo, nome);
    }

    internal void Confirmar() => File.Move(nome, nome + ".OK");
    internal void Remover(bool confirmado) => File.Delete(confirmado ? nome + ".OK" : nome);

    static IEnumerable<string> Diarios(string pasta) => Directory.EnumerateFiles(pasta, ".PMVNI-*.LOTE*")
        .Where(c =>
        {
            var nome = Path.GetFileName(c);
            const int prefixo = 7; // ".PMVNI-"
            return nome.Length > prefixo + 32 && nome.StartsWith(".PMVNI-", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(nome.AsSpan(prefixo, 32), "N", out _) &&
                nome[(prefixo + 32)..].ToUpperInvariant() is ".LOTE" or ".LOTE.OK";
        });

    internal static bool HaPendencias(string pasta) => Diarios(pasta).Any();

    // Só após confirmação. Nunca aceite caminhos do diário fora da pasta selecionada,
    // nomes livres de temporários ou substituição de um PDF alterado por terceiros.
    internal static void Recuperar(string pasta)
    {
        using var trava = Travar(pasta);
        foreach (var caminho in Diarios(pasta).ToArray())
        {
            var info = new FileInfo(caminho);
            if (info.LinkTarget != null || info.Length > 4 * 1024 * 1024) throw Invalido(caminho);
            Item[] itens;
            try
            {
                using var arquivo = info.OpenRead();
                itens = JsonSerializer.Deserialize<Item[]>(arquivo) ?? throw Invalido(caminho);
            }
            catch (JsonException) { throw Invalido(caminho); }
            var destinos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in itens)
            {
                if (item is null || !Guid.TryParseExact(item.Id, "N", out _) || !ids.Add(item.Id) ||
                    string.IsNullOrEmpty(item.Destino) || !item.Destino.EndsWith(" - APROVADO.PDF", StringComparison.OrdinalIgnoreCase) ||
                    item.Destino.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !destinos.Add(item.Destino) ||
                    !Hash(item.Novo) || item.Anterior != null && !Hash(item.Anterior)) throw Invalido(caminho);
            }
            var confirmado = caminho.EndsWith(".OK", StringComparison.OrdinalIgnoreCase);
            foreach (var item in itens.Reverse()) RecuperarItem(pasta, item, confirmado);
            File.Delete(caminho);
        }

        static bool Hash(string? hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);
        static IOException Invalido(string caminho) => new($"Confira o registro de emissão {Path.GetFileName(caminho)}. O conteúdo é inválido.");
    }

    static void RecuperarItem(string pasta, Item item, bool confirmado)
    {
        var destino = Path.Combine(pasta, item.Destino);
        var copia = Path.Combine(pasta, ".PMVNI-" + item.Id + ".BAK");
        var temporario = Path.Combine(pasta, ".PMVNI-" + item.Id + ".TMP");
        IOException Conflito() => new($"O arquivo {item.Destino} ou uma de suas cópias diverge do registro de emissão. Confira a pasta antes de continuar.");
        string? Ler(string caminho)
        {
            if (new FileInfo(caminho).LinkTarget is not null) throw Conflito();
            return CopiaAprovacao.EstadoDoDestino(caminho)?.Sha256;
        }
        var atual = Ler(destino);
        var backup = Ler(copia);
        var pendente = Ler(temporario);
        if (pendente != null && pendente != item.Novo || backup != null && backup != item.Anterior) throw Conflito();
        if (confirmado)
        {
            if (atual != item.Novo) throw Conflito();
        }
        else if (atual != item.Anterior)
        {
            // A presença do temporário indica que o destino ainda não foi trocado.
            if (pendente != null || atual != null && atual != item.Novo || backup != item.Anterior) throw Conflito();
            if (backup is null) File.Delete(destino);
            else if (atual is null) File.Move(copia, destino);
            else File.Replace(copia, destino, null);
            backup = null;
        }
        if (backup != null) File.Delete(copia);
        if (pendente != null) File.Delete(temporario);
    }
}
