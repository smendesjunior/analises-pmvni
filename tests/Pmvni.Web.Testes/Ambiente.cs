using System.Runtime.CompilerServices;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Xunit;

// Um único WebView2 por vez: as classes de teste não rodam em paralelo.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Pmvni.Web.Testes;

/// <summary>Os testes rodam dentro do pacote MSIX do shell do Claude, que virtualiza o AppData: a pasta de dados vai para
/// tests\saida\dados (ignorada pelo git) pela variável PMVNI_DADOS_DIR, antes de qualquer uso de PastaDados.</summary>
internal static class Ambiente
{
    [ModuleInitializer]
    internal static void Inicializar()
    {
        Environment.SetEnvironmentVariable(PastaDados.VariavelAmbiente, Path.Combine(RaizRepositorio(), "tests", "saida", "dados"));
    }

    internal static string RaizRepositorio()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "EditorRelatoriosPMVNI.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada a partir de " + AppContext.BaseDirectory);
    }

    /// <summary>Resultado de render mínimo (com &lt;head&gt;, como o do renderizador) para os testes.</summary>
    internal static ResultadoRender Resultado(string corpo, string cabecaExtra = "") =>
        new($"<!DOCTYPE html>\n<html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>t</title>{cabecaExtra}</head><body>{corpo}</body></html>",
            Array.Empty<string>(), Array.Empty<RefElemento>());

    internal static readonly ConfigFolhas Cfg = new("data:,", "E", "P {n} DE {t}");

    /// <summary>2026-11-29: os corpus cabiam na largura só por causa do selo "INFORMAÇÕES DIVERGENTES" (sem quebra) que passava da
    /// borda da tabela de índices; com o modelo corrigido eles cabem. Os testes que precisam de escala de impressão (k &gt; 1) põem aqui,
    /// logo depois do primeiro título de seção, uma linha sem quebra mais larga que a área.</summary>
    internal static ResultadoRender ComLinhaLarga(ResultadoRender r)
    {
        var i = r.Html.IndexOf("</h2>", StringComparison.Ordinal);
        Assert.True(i > 0, "o relatório não tem título de seção");
        var linha = "<p style=\"white-space:nowrap\">" + string.Concat(Enumerable.Repeat("LINHA LARGA ", 9)) + "</p>";
        return r with { Html = r.Html.Insert(i + 5, linha) };
    }
}
