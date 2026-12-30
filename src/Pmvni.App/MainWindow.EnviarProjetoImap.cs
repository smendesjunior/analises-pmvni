using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task PrepararEmailProjetoAsync(string nome, byte[] pdf)
    {
        if (Path.GetFileName(nome) != nome || nome.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !string.Equals(Path.GetExtension(nome), ".pdf", StringComparison.OrdinalIgnoreCase) ||
            !pdf.AsSpan().StartsWith("%PDF-"u8))
            throw new InvalidDataException("Atualize a pasta e selecione um PDF válido.");

        var ct = vidaCorreio.Token;
        var sessao = await AbrirContaProjetosAsync();
        var central = await CentralAsync();
        if (sessao.Conta.LimiteBytes is { } limite && pdf.LongLength > limite)
            throw new InvalidOperationException("O PDF excede o limite de anexos da conta institucional.");

        // Como nos relatórios, NovaAsync aguarda a cópia do anexo para o cofre do compositor.
        var pasta = CofreCorreio.PastaPrivada(Path.Combine(Path.GetTempPath(), "Pmvni.Impressao", Guid.NewGuid().ToString("N")));
        try
        {
            var arquivo = Path.Combine(pasta, nome);
            await File.WriteAllBytesAsync(arquivo, pdf, ct);
            ct.ThrowIfCancellationRequested();
            if (!ReferenceEquals(central.Sessao(sessao.Conta.Id), sessao))
                throw new InvalidOperationException("A conta de e-mail mudou. Abra o projeto novamente.");
            await ComposicaoEmail(central).NovaAsync(sessao.Conta.Id, Path.GetFileNameWithoutExtension(nome),
                [arquivo], para: "", ct: ct);
        }
        finally { ApagarPastaDeImpressao(pasta); }
    }
}
