namespace Pmvni.App;

/// <summary>Retém em memória apenas documentos pequenos. As demais cópias ficam em
/// arquivos exclusivos que o Windows remove quando o último identificador é fechado.</summary>
internal sealed class ReservaDePranchas(long limiteMemoria = 32L << 20, long limiteTotal = 2L << 30) : IDisposable
{
    const long LimiteArquivo = 256L << 20;
    readonly Dictionary<(string Caminho, bool Previa), PdfReservado> arquivos = [];
    long memoria, total;

    internal static byte[] LerEntrada(string caminho, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var fluxo = File.OpenRead(caminho);
        if (fluxo.Length > LimiteArquivo) throw new InvalidDataException("A prancha ultrapassa o limite de 256 MB por PDF.");
        var dados = new byte[(int)fluxo.Length];
        for (var pos = 0; pos < dados.Length; pos += 1 << 20)
        {
            ct.ThrowIfCancellationRequested();
            fluxo.ReadExactly(dados.AsSpan(pos, Math.Min(1 << 20, dados.Length - pos)));
        }
        return dados;
    }

    internal PdfReservado Guardar(string caminho, bool previa, byte[] dados, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (arquivos.Remove((caminho, previa), out var anterior))
        {
            if (anterior.EmMemoria) memoria -= anterior.Tamanho;
            total -= anterior.Tamanho;
            anterior.Dispose();
        }
        if (dados.LongLength > LimiteArquivo || total + dados.LongLength > limiteTotal)
            throw new InvalidDataException("As pranchas e prévias ultrapassam 256 MB por PDF ou 2 GB no conjunto. Divida a emissão em lotes menores.");
        var pdf = new PdfReservado(dados, emDisco: memoria + dados.Length > limiteMemoria);
        arquivos.Add((caminho, previa), pdf);
        total += dados.Length;
        if (pdf.EmMemoria) memoria += dados.Length;
        return pdf;
    }

    public void Dispose()
    {
        foreach (var pdf in arquivos.Values) pdf.Dispose();
        arquivos.Clear();
    }
}

internal sealed class PdfReservado : IDisposable
{
    readonly FileStream? arquivo;
    readonly byte[]? memoria;
    internal int Tamanho { get; }
    internal bool EmMemoria => arquivo is null;

    internal PdfReservado(byte[] dados, bool emDisco = false)
    {
        Tamanho = dados.Length;
        if (!emDisco) { memoria = dados; return; }
        arquivo = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try { arquivo.Write(dados); }
        catch { arquivo.Dispose(); throw; }
    }

    internal byte[] Ler()
    {
        if (arquivo is null) return memoria!;
        lock (arquivo)
        {
            arquivo.Position = 0;
            var bytes = new byte[Tamanho];
            arquivo.ReadExactly(bytes);
            return bytes;
        }
    }

    public void Dispose()
    {
        if (arquivo is not null) lock (arquivo) arquivo.Dispose();
    }
}

internal sealed class PreviasDePranchas
{
    readonly Dictionary<PranchaAprovacao, PdfReservado> previas = [];
    internal byte[] this[PranchaAprovacao arquivo] => previas[arquivo].Ler();
    internal int Count => previas.Count;
    internal void Guardar(PranchaAprovacao prancha, byte[] bytes) => previas.Add(prancha, prancha.ReservarPrevia(bytes));
    internal PdfReservado De(PranchaAprovacao prancha) => previas[prancha];
}
