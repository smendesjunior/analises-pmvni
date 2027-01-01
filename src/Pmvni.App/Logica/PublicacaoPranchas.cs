using System.Security.Cryptography;
using Pmvni.Revisao;

namespace Pmvni.App;

internal sealed record ReciboPrancha(string Destino, string Sha256, PdfReservado? Via)
{
    internal string CaminhoRecuperacao { get; } = Path.Combine(Path.GetDirectoryName(Destino)!,
        $"VIA EMITIDA - {Guid.NewGuid():N}.PDF");

    internal async Task<byte[]> LerConferidaAsync()
    {
        try
        {
            var pdf = await File.ReadAllBytesAsync(Destino);
            if (Convert.ToHexStringLower(SHA256.HashData(pdf)) == Sha256) return pdf;
            throw new IOException("O PDF mudou após a emissão.");
        }
        catch (Exception e) when (Via is not null && e is IOException or UnauthorizedAccessException)
        {
            var bytes = Via.Ler();
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != Sha256)
                throw new IOException("A via reservada não corresponde à emissão. Arquivamento interrompido.", e);
            await using var saida = new FileStream(CaminhoRecuperacao, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await saida.WriteAsync(bytes);
            saida.Flush(true);
            throw new IOException($"Não foi possível confirmar o PDF publicado. Use a via emitida em {CaminhoRecuperacao} para registrar o QR.", e);
        }
    }
}

/// <summary>Prepara todas as assinaturas antes de publicar. Em caso de falha, desfaz em ordem inversa
/// só as saídas que ainda têm o conteúdo publicado por esta emissão.</summary>
internal sealed record EmissaoAprovacao(string Pasta, IReadOnlyList<CopiaAprovacao> Itens)
{
    sealed record Saida(CopiaAprovacao Item, string Temporario, string Anterior, string Hash, string Id);

    static void RemoverTemporario(string caminho, string hash)
    {
        // Um sincronizador pode ainda estar lendo a prancha. Reconfira o conteúdo
        // a cada tentativa e mantenha a leitura sem permitir escrita até a exclusão.
        for (var tentativa = 0; ; tentativa++)
        {
            try
            {
                using var arquivo = File.Open(caminho, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (Convert.ToHexStringLower(SHA256.HashData(arquivo)) != hash)
                    throw new IOException($"O temporário {Path.GetFileName(caminho)} foi alterado e foi preservado.");
                File.Delete(caminho);
                return;
            }
            catch (FileNotFoundException) { return; }
            catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) is 32 or 33 && tentativa < 8)
            {
                Thread.Sleep(25);
            }
        }
    }

    internal IReadOnlyList<ReciboPrancha> Gravar(Func<CopiaAprovacao, byte[]> assinar, Action<Exception>? falhaDeLimpeza = null,
        ReservaDePranchas? reserva = null)
    {
        using var trava = DiarioPranchas.Travar(Pasta);
        if (DiarioPranchas.HaPendencias(Pasta))
            throw new IOException("Existe uma emissão interrompida. Escolha a pasta novamente para conferir os arquivos.");
        var diario = new DiarioPranchas(Pasta);
        var preparadas = new List<Saida>(Itens.Count);
        var completas = 0;
        var recibos = new List<ReciboPrancha>(Itens.Count);
        var publicadas = new Stack<Saida>(Itens.Count);
        void Limpar(string caminho, string? hash = null)
        {
            try
            {
                if (hash is null) File.Delete(caminho);
                else RemoverTemporario(caminho, hash);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { falhaDeLimpeza?.Invoke(e); }
        }
        foreach (var item in Itens) item.ConferirDestino();
        try
        {
            foreach (var item in Itens)
            {
                var pdf = assinar(item);
                var id = Guid.NewGuid().ToString("N");
                var nome = Path.Combine(Pasta, $".PMVNI-{id}");
                var saida = new Saida(item, nome + ".TMP", nome + ".BAK", Convert.ToHexStringLower(SHA256.HashData(pdf)), id);
                recibos.Add(new(item.Destino, saida.Hash, reserva?.Guardar(item.Destino, false, pdf)));
                using var arquivo = new FileStream(saida.Temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                preparadas.Add(saida);
                arquivo.Write(pdf);
                arquivo.Flush(true);
                completas++;
            }

            diario.Registrar(preparadas.Select(s => new DiarioPranchas.Item(Path.GetFileName(s.Item.Destino),
                s.Id, s.Item.Anterior?.Sha256, s.Hash)));
            foreach (var saida in preparadas)
            {
                var item = saida.Item;
                item.ConferirDestino();
                if (item.Substituir) File.Replace(saida.Temporario, item.Destino, saida.Anterior);
                else File.Move(saida.Temporario, item.Destino);
                publicadas.Push(saida);
                // Entre a conferência e a troca um sincronizador ainda poderia ter alterado a versão anterior.
                if (item.Anterior is not null && !item.Anterior.MesmoConteudo(EstadoDisco.Ler(saida.Anterior)))
                    throw new IOException($"O arquivo {Path.GetFileName(item.Destino)} mudou durante a gravação.");
            }
            diario.Confirmar();
        }
        catch (Exception erro)
        {
            var pendencias = new List<string>();
            foreach (var saida in publicadas)
            {
                var destino = saida.Item.Destino;
                try
                {
                    var atual = CopiaAprovacao.EstadoDoDestino(destino);
                    if (atual is null)
                    {
                        if (saida.Item.Substituir) File.Move(saida.Anterior, destino);
                    }
                    else if (atual.Sha256 != saida.Hash) throw new IOException("O PDF recém-emitido foi alterado por outro programa.");
                    else if (saida.Item.Substituir) File.Replace(saida.Anterior, destino, null);
                    else File.Delete(destino);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    falhaDeLimpeza?.Invoke(e);
                    pendencias.Add(Path.GetFileName(destino));
                }
            }
            // Em rede, uma troca que terminou com erro também pode ter deixado a cópia anterior.
            foreach (var saida in preparadas.Where(s => File.Exists(s.Anterior)))
                pendencias.Add($"{Path.GetFileName(saida.Item.Destino)} (cópia anterior em {Path.GetFileName(saida.Anterior)})");
            if (pendencias.Count > 0)
                throw new IOException("Emissão interrompida. Confira estes arquivos na pasta de destino antes de repetir. " +
                    string.Join(", ", pendencias), erro);
            diario.Remover(confirmado: false);
            throw;
        }
        finally
        {
            // As trocas consomem os temporários em ordem. Um arquivo recriado
            // com o mesmo nome depois da troca já não pertence a esta emissão.
            for (var i = publicadas.Count; i < preparadas.Count; i++)
                Limpar(preparadas[i].Temporario, i < completas ? preparadas[i].Hash : null);
        }
        foreach (var saida in preparadas.Where(s => s.Item.Substituir)) Limpar(saida.Anterior);
        if (preparadas.All(s => !File.Exists(s.Anterior)))
            try { diario.Remover(confirmado: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { falhaDeLimpeza?.Invoke(e); }
        return recibos;
    }
}
