using Microsoft.UI.Xaml;
using System.Text.Json;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // A abertura e a primeira navegação já ocorreram. Só inicia os cenários pedidos para este pacote.
    async Task ExecutarAutotestesAsync(string versaoWebView2)
    {
        var pedidos = Environment.GetEnvironmentVariable("PMVNI_CENARIOS") ?? "abertura";
        var executados = new List<string>();
        foreach (var nome in pedidos.Split(',', StringSplitOptions.TrimEntries))
        {
            try
            {
                switch (nome)
                {
                    case "abertura": break;
                    case "comandos": ConferirComandos(); break;
                    case "sites": ExigirSucesso(await AutotesteJanelas.ConferirAsync()); break;
                    case "agentes": ExigirSucesso(AutotesteDosAgentes()); break;
                    case "consumo": await AutotesteConsumo.ConferirAsync(); break;
                    case "edicao": await ConferirJanelasDeEdicaoAsync(); break;
                    case "despacho": await AutotesteGrupoDespacho.ConferirAsync(); break;
                    case "correio": ConferirBuscaCorreio(); break;
                    case "cad": ConferirHistoricoCad(); break;
                    case "pdfjs": Autoteste.ConferirPdfJs(); break;
                    case "pdf": await ConferirPaginaPdfAsync(); break;
                    default: throw new ArgumentException("Cenário desconhecido.");
                }
                executados.Add(nome);
            }
            catch (Exception e) { throw new InvalidOperationException($"Falha no cenário {nome}.", e); }
        }
        Autoteste.GravarSucesso(versaoWebView2, executados);

        static void ExigirSucesso(Dictionary<string, object?> dados)
        {
            if (dados.GetValueOrDefault("ok") is not true)
                throw new InvalidOperationException(JsonSerializer.Serialize(dados));
        }
    }

    void ConferirBuscaCorreio()
    {
        // Exercita o cabeçalho nativo sem abrir uma caixa postal ou o Thunderbird.
        foreach (var largura in new[] { 320, 480, 559, 560, 768, 1280, 1920 })
        {
            AjustarBuscaDoCorreio(largura);
            var compacto = largura < 560;
            if (double.IsNaN(PesquisaCorreio.Width) != compacto ||
                (DadosPastaCorreio.Visibility == Visibility.Collapsed) != compacto ||
                (!compacto && (PesquisaCorreio.Width < 240 || PesquisaCorreio.Width > 400)))
                throw new InvalidOperationException("Busca de e-mail com largura inconsistente.");
        }
        FecharBuscaDoCorreio();
    }

    static void ConferirHistoricoCad()
    {
        using var historico = JsonDocument.Parse("""
            {"historico":[{"modelo":"a","pergunta":"x","resposta":"y"},{"modelo":"b"},{"pergunta":"sem modelo"}]}
            """);
        if (HistoricoDaConversaCad(historico.RootElement, "a").Length != 1 ||
            HistoricoDaConversaCad(historico.RootElement, "c").Length != 0)
            throw new InvalidOperationException("Histórico CAD misturou modelos.");
    }

    void ConferirComandos()
    {
        var faltantes = Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m)).Concat(Faixas.CartoesDaTelaInicial(m)))
            .Where(c => c.Tipo != TipoComando.Menu && !manipuladores.ContainsKey(c.Id)).Select(c => c.Id).Distinct().ToList();
        if (faltantes.Count > 0) throw new InvalidOperationException("Comandos sem ação: " + string.Join(", ", faltantes));
    }
}
