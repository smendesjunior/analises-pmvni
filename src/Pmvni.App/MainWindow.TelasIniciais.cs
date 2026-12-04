using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Pmvni.App;

/// <summary>Desenvolvimento (modo --captura): as telas iniciais de Despachos e Relatórios nos temas claro e escuro, em larguras estreita e
/// larga, com as medidas (largura do conteúdo, colunas, cartões, glifos e Recentes) e o clique de cada cartão e de cada recente conferido
/// pela interceptação (nada é aberto). Grava telas-iniciais-*.png e telas-iniciais.json.</summary>
public sealed partial class MainWindow
{
    internal async Task CapturarTelasIniciaisAsync(string pasta)
    {
        var tamanho = AppWindow.Size;
        var escala = Raiz.XamlRoot?.RasterizationScale ?? 1.0;
        var resultado = new JsonArray();
        // Recentes reais de exemplo (arquivos do corpus de testes) só durante a captura; no fim volta a lista do usuário.
        var corpus = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "tests", "corpus", "agentes"));
        var exemplos = Directory.Exists(corpus) ? Directory.GetFiles(corpus, "*.rpmvni").Select(c => (Path.GetFileName(c), c)).ToList() : [];
        R.TextoVazio.DefinirRecentes(exemplos);
        foreach (var (modulo, tela) in new[] { (Modulo.Despachos, PaginaDeDespachos.Vazio), (Modulo.Relatorios, R.TextoVazio) })
        {
            await MudarModuloAsync(modulo);
            foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
                foreach (var largura in new[] { 760, 1100, 1600 })
                {
                    Raiz.RequestedTheme = tema;
                    AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(largura * escala), tamanho.Height));
                    await Task.Delay(700);
                    var medida = tela.Medir(Raiz);
                    medida["modulo"] = modulo.ToString();
                    medida["largura_janela"] = Raiz.ActualWidth;
                    resultado.Add(medida);
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"telas-iniciais-{modulo.ToString().ToLowerInvariant()}-{(tema == ElementTheme.Dark ? "escuro" : "claro")}-{largura}.png"));
                }
            // Clique de cada cartão, recente e atalho: o id que chegaria à janela.
            var cliques = new JsonArray();
            var recebido = "";
            tela.Interceptar = id => recebido = id;
            try
            {
                foreach (var b in tela.Clicaveis.ToList())
                {
                    recebido = "";
                    if (b.IsEnabled) new ButtonAutomationPeer(b).Invoke();
                    await Task.Delay(50);
                    cliques.Add(new JsonObject { ["botao"] = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b), ["habilitado"] = b.IsEnabled, ["comando"] = recebido });
                }
            }
            finally { tela.Interceptar = null; }
            resultado.Add(new JsonObject { ["modulo"] = modulo.ToString(), ["cliques"] = cliques, ["rotulos"] = new JsonArray(tela.RotulosDasAcoes.Select(r => (JsonNode?)r).ToArray()) });
        }
        Raiz.RequestedTheme = ElementTheme.Default;
        AppWindow.Resize(tamanho);
        AtualizarRecentes();
        File.WriteAllText(Path.Combine(pasta, "telas-iniciais.json"), resultado.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
