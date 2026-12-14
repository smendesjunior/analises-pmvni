using Windows.ApplicationModel.DataTransfer;

namespace Pmvni.App;

/// <summary>Copiar e Copiar citação do leitor da legislação (desenho §11.7): o texto vai para a área de transferência do Windows. Com
/// <see cref="Simular"/> ligado só é registrado em <see cref="Copiados"/>. Não retém o texto das cópias reais.</summary>
internal static class AreaTransferencia
{
    public static bool Simular { get; set; }

    public static List<string> Copiados { get; } = [];

    public static bool Copiar(string texto)
    {
        if (Simular) { Copiados.Add(texto); return true; }
        try
        {
            var pacote = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            pacote.SetText(texto);
            Clipboard.SetContent(pacote);
            Clipboard.Flush();
            return true;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("area-transferencia", e);
            return false;
        }
    }
}
