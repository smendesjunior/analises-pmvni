using System.Runtime.InteropServices;
using System.Text;

namespace Pmvni.Agentes;

/// <summary>Recupera o compartilhamento UNC de uma unidade mapeada na sessão Windows atual.</summary>
public static class CaminhoCompartilhado
{
    public static string? Obter(string caminho)
    {
        if (caminho.StartsWith(@"\\", StringComparison.Ordinal)) return caminho;
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(caminho) || caminho.Length < 3 || caminho[1] != ':') return null;
        var nome = new StringBuilder(512);
        int tamanho = nome.Capacity;
        var erro = WNetGetConnection(caminho[..2], nome, ref tamanho);
        if (erro == 234) // ERROR_MORE_DATA
        {
            nome.EnsureCapacity(tamanho);
            erro = WNetGetConnection(caminho[..2], nome, ref tamanho);
        }
        return erro == 0 ? Path.Combine(nome.ToString(), caminho[3..]) : null;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    static extern int WNetGetConnection(string unidade, StringBuilder remoto, ref int tamanho);
}
