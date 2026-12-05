using Windows.ApplicationModel.DataTransfer;

namespace Pmvni.App;

/// <summary>Copiar e Copiar citação do leitor da legislação (desenho §11.7): o texto vai para a área de transferência do Windows. Com
/// <see cref="Simular"/> ligado só é registrado em <see cref="Copiados"/>, que guarda também o que foi copiado de verdade.</summary>
internal static class AreaTransferencia
{
    public static bool Simular { get; set; }

    public static List<string> Copiados { get; } = [];

    public static void Copiar(string texto)
    {
        Copiados.Add(texto);
        if (Simular) return;
        var pacote = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        pacote.SetText(texto);
        // O texto continua na área de transferência depois de o editor fechar. A área presa por outro programa (CLIPBRD_E_CANT_OPEN)
        // também falha no SetContent: registra em vez de a exceção sair do clique.
        try { Clipboard.SetContent(pacote); Clipboard.Flush(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { RegistroErros.Gravar("area-transferencia", e); }
    }
}
