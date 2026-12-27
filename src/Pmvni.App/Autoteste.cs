using System.Security.Principal;
using System.Text.Json;
using Pmvni.Legislacao;

namespace Pmvni.App;

/// <summary>Argumento --autoteste &lt;arquivo.json&gt;: depois da primeira navegação, grava o resultado e fecha o app.</summary>
internal static class Autoteste
{
    static string? arquivo;
    public static int CodigoSaida { get; private set; }

    public static bool Ativo => arquivo is not null;

    public static void Configurar(string[] args)
    {
        var i = Array.IndexOf(args, "--autoteste");
        if (i >= 0 && i + 1 < args.Length && Argumentos.Caminho(args[i + 1]) is { } destino)
        {
            arquivo = destino;
            CodigoSaida = 1;
        }
    }

    public static void ConferirPdfJs()
    {
        if (!RecursosLegislacao.ConferirPdfJs(out var divergentes))
            throw new InvalidDataException("PDF.js diverge do VERSAO.json: " + string.Join(", ", divergentes.Take(5)));
    }

    public static void GravarSucesso(string versaoWebView2, List<string> executados)
    {
        if (string.IsNullOrWhiteSpace(versaoWebView2)) throw new InvalidOperationException("WebView2 sem versão.");
        Gravar(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["webview2"] = versaoWebView2,
            ["baseDir"] = AppContext.BaseDirectory,
            ["elevado"] = Elevado(),
            ["compilacao"] = Atualizador.Compilacao,
            ["versao"] = Atualizador.Versao,
            ["cenarios"] = executados,
        });
    }

    public static void GravarErro(string erro) => Gravar(new Dictionary<string, object?>
    {
        ["ok"] = false,
        ["erro"] = erro,
        ["baseDir"] = AppContext.BaseDirectory,
        ["elevado"] = Elevado(),
    });

    static bool Elevado()
    {
        using var identidade = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identidade).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // Grava num temporário ao lado e renomeia: quem espera pelo arquivo nunca lê JSON pela metade.
    static void Gravar(Dictionary<string, object?> dados)
    {
        if (arquivo is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        var temporario = arquivo + ".tmp";
        File.WriteAllText(ArquivoGerado.Caminho(temporario), JsonSerializer.Serialize(dados, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporario, ArquivoGerado.Caminho(arquivo), overwrite: true);
        CodigoSaida = dados.TryGetValue("ok", out var resultado) && resultado is true ? 0 : 1;
        arquivo = null; // grava uma vez só
    }
}
