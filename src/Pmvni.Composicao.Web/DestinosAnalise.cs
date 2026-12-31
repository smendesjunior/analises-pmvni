using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pmvni.Composicao.Web;

/// <summary>Protege a entrada antes de a linha de comando abrir o pacote ou gerar o par PDF/recibo.</summary>
public static class DestinosAnalise
{
    public static void Conferir(string entrada, string pdf)
    {
        entrada = Path.GetFullPath(entrada);
        pdf = ArquivoGerado.Caminho(Path.GetFullPath(pdf));
        if (Path.GetExtension(entrada).ToLowerInvariant() is not (".json" or ".rpmvni")
            || !Path.GetExtension(pdf).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A entrada deve ser um arquivo .json ou .rpmvni e a saída deve ser um .pdf.");
        var caminhos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var arquivos = new HashSet<(uint Volume, uint Alto, uint Baixo)>();
        foreach (var caminho in new[] { entrada, pdf, ArquivoGerado.Caminho(Exportador.CaminhoReciboDe(pdf)) })
        {
            if (caminho.AsSpan(Path.GetPathRoot(caminho)!.Length).Contains(':')
                || caminho.StartsWith(@"\\.\", StringComparison.Ordinal))
                throw new ArgumentException("Use caminhos de arquivo sem dispositivos ou fluxos alternativos.");
            // Marcadores de sincronização do OneDrive também são pontos de reanálise, mas não são links.
            var arquivo = new FileInfo(caminho);
            for (FileSystemInfo? parte = arquivo; parte is not null;
                parte = parte is FileInfo f ? f.Directory : ((DirectoryInfo)parte).Parent)
                if (parte.LinkTarget is not null)
                    throw new ArgumentException("Escolha caminhos sem links simbólicos ou junções para a exportação.");
            if (!caminhos.Add(caminho) || (arquivo.Exists && !arquivos.Add(Identidade(caminho))))
                throw new ArgumentException("Os caminhos de entrada, do PDF e do recibo devem indicar arquivos diferentes.");
        }
    }

    // Nomes curtos, unidades mapeadas e links físicos podem apontar para a mesma entrada.
    static (uint, uint, uint) Identidade(string caminho)
    {
        using var arquivo = File.OpenHandle(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandle(arquivo, out var info))
            throw new IOException("Não foi possível conferir a identidade dos arquivos de exportação.",
                new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        return (info.Volume, info.IndiceAlto, info.IndiceBaixo);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct InformacaoArquivo
    {
        public uint Atributos;
        public System.Runtime.InteropServices.ComTypes.FILETIME Criacao, Acesso, Modificacao;
        public uint Volume, TamanhoAlto, TamanhoBaixo, NumeroLinks, IndiceAlto, IndiceBaixo;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle arquivo, out InformacaoArquivo info);
}
