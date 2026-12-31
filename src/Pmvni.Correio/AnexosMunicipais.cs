using MimeKit;
using Pmvni.Revisao;

namespace Pmvni.Correio;

public sealed record ArquivoRecebido(string Nome, Func<Stream, CancellationToken, Task> Baixar)
{
    // Os fluxos pertencem ao MIME aberto. Copie apenas o anexo escolhido e
    // mantenha uma mensagem encaminhada inteira, inclusive os anexos dela.
    internal static IEnumerable<ArquivoRecebido> DaMensagem(MimeMessage mensagem)
    {
        foreach (var parte in mensagem.Attachments)
        {
            if (parte is MessagePart { Message: { } aninhada })
                yield return new(parte.ContentDisposition?.FileName ?? parte.ContentType.Name ?? "mensagem.eml",
                    (destino, ct) => aninhada.WriteToAsync(destino, ct));
            else if (parte is MimePart { Content: { } conteudo } arquivo)
                yield return new(arquivo.FileName ?? "Anexo", (destino, ct) => conteudo.DecodeToAsync(destino, ct));
        }
    }
}

public static class AnexosMunicipais
{
    internal static string RaizTemporaria => Path.Combine(Path.GetTempPath(), "PMVNI-AnexosCorreio");

    // Só o dono da reserva pode usar os arquivos. O Windows libera a reserva mesmo se o Editor for interrompido.
    internal static FileStream Reservar(string pasta) => new(Path.Combine(pasta, ".em-uso"), FileMode.CreateNew,
        FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    internal static void LimparOrfas(string raiz)
    {
        try
        {
            var diretorio = new DirectoryInfo(raiz);
            if (!diretorio.Exists || diretorio.LinkTarget is not null) return;
            foreach (var pasta in diretorio.EnumerateDirectories())
            {
                try
                {
                    if (!Guid.TryParseExact(pasta.Name, "N", out _) || pasta.LinkTarget is not null) continue;
                    // Entre criar a pasta e reservar, uma segunda janela pode iniciar a própria limpeza.
                    if (pasta.CreationTimeUtc > DateTime.UtcNow.AddMinutes(-1) && !pasta.EnumerateFiles("*.anexo").Any()) continue;
                    using (Reservar(pasta.FullName))
                    {
                        foreach (var arquivo in pasta.EnumerateFiles("*.anexo"))
                            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(arquivo.Name), "N", out _) &&
                                arquivo.LinkTarget is null) arquivo.Delete();
                    }
                    pasta.Delete(recursive: false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Em uso ou com itens alheios. */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Outra instância pode estar limpando. */ }
    }

    public static async Task<CopiaDeAnexos> SalvarAsync(string raizEscolhida, Func<string> raizAtual,
        string processo, string destino, IEnumerable<ArquivoRecebido> arquivos, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var raiz = CofreCorreio.PastaPrivada(RaizTemporaria);
        LimparOrfas(raiz);
        var isolada = CofreCorreio.PastaPrivada(Path.Combine(raiz, Guid.NewGuid().ToString("N")));
        var prontos = new List<(string Origem, string Nome)>();
        var falhas = new List<string>();
        var temporarios = new List<string>();
        CopiaDeAnexos copia = new([], []);
        try
        {
            using var reserva = Reservar(isolada);
            foreach (var arquivo in arquivos)
            {
                ct.ThrowIfCancellationRequested();
                var caminho = Path.Combine(isolada, Guid.NewGuid().ToString("N") + ".anexo");
                try
                {
                    await using (var fluxo = new FileStream(caminho, FileMode.CreateNew, FileAccess.Write,
                        FileShare.None, 65536, FileOptions.Asynchronous))
                    {
                        temporarios.Add(caminho);
                        await arquivo.Baixar(fluxo, ct).ConfigureAwait(false);
                        await fluxo.FlushAsync(ct).ConfigureAwait(false);
                    }
                    prontos.Add((caminho, arquivo.Nome));
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    falhas.Add($"{AnexosDoCorreio.NomeDeArquivo(arquivo.Nome)} · falha no download");
                }
            }
            ct.ThrowIfCancellationRequested();
            // Após iniciar a publicação, concluir e devolver os comprovantes inclusive em falha parcial.
            if (prontos.Count > 0)
                copia = await Task.Run(() => AnexosDoCorreio.Copiar(destino, prontos, validar: () =>
                    AnexosDoCorreio.ValidarDestino(raizEscolhida, raizAtual(), processo, destino)), ct).ConfigureAwait(false);
        }
        finally
        {
            // Um bloqueio transitório durante a limpeza não deve ocultar o cancelamento
            // nem os comprovantes que permitem desfazer uma cópia já concluída.
            if (!await LimparAsync(isolada, temporarios).ConfigureAwait(false))
                falhas.Add("O Windows não liberou todos os arquivos da pasta temporária protegida.");
        }
        return new(copia.Salvos, [.. falhas, .. copia.Falhas]);
    }

    static async Task<bool> LimparAsync(string isolada, List<string> temporarios)
    {
        for (int tentativa = 0; ; tentativa++)
        {
            for (int i = temporarios.Count - 1; i >= 0; i--)
            {
                try
                {
                    File.Delete(temporarios[i]);
                    temporarios.RemoveAt(i);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            try
            {
                Directory.Delete(isolada, recursive: false);
                return true;
            }
            catch (DirectoryNotFoundException) { return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (tentativa > 0) return false;
                await Task.Delay(120).ConfigureAwait(false);
            }
        }
    }
}
