using System.ComponentModel;
using System.Diagnostics;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Abre arquivos e pastas fora do editor, pelo shell do Windows (desenho §9): só o que <see cref="AbrirExterno.Permitido"/>
/// aceita (documentos e imagens conhecidos, arquivos comuns). Com <see cref="Simular"/>
/// ligado nenhum programa abre: só registra o caminho em <see cref="Registradas"/>.</summary>
internal static class AberturaExterna
{
    /// <summary>Só registra, não abre nada.</summary>
    public static bool Simular { get; set; }

    /// <summary>O que teria sido aberto em modo <see cref="Simular"/>: o caminho do arquivo ou <c>explorador: &lt;caminho&gt;</c>.</summary>
    public static List<string> Registradas { get; } = [];

    /// <summary>Abre o arquivo no programa padrão. false com o motivo (em português) se a lista de permissão recusou ou se o Windows não
    /// achou programa para ele; nesse caso nada foi aberto nem registrado.</summary>
    public static bool Abrir(string caminho, out string? motivo)
    {
        if (!AbrirExterno.Permitido(caminho, out motivo)) return false;
        if (Simular) { Registradas.Add(caminho); return true; }
        try
        {
            TravaDeProgramas.Iniciar(new ProcessStartInfo(caminho) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            motivo = "O Windows não conseguiu abrir o arquivo: " + e.Message;
            return false;
        }
    }

    /// <summary>Abre a pasta no Explorador (Ajustes: pasta de processos, do kit, de recuperação, de dados). Com <see cref="Simular"/>, só registra.</summary>
    public static bool AbrirPasta(string pasta) => Explorador(pasta, selecionar: false);

    /// <summary>Seleciona o arquivo ou a pasta sem abrir o item.</summary>
    public static bool MostrarNoExplorador(string caminho) => Explorador(caminho, selecionar: true);

    static bool Explorador(string caminho, bool selecionar)
    {
        if (Simular) { Registradas.Add((selecionar ? "explorador: " : "pasta: ") + caminho); return true; }
        try
        {
            // O Explorador lê "/select,<caminho>" como um argumento só; as aspas protegem os espaços do caminho.
            var argumentos = (selecionar ? "/select," : "") + "\"" + caminho + "\"";
            using var explorador = TravaDeProgramas.Iniciar(new ProcessStartInfo("explorer.exe") { Arguments = argumentos, UseShellExecute = false });
            return explorador is not null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("[explorador] " + e.Message);
            return false;
        }
    }
}
