using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Pmvni.App;

/// <summary>Autoteste das janelas dos sites (1.0.0): reproduz, com uma página fictícia (sem rede, sem portal e sem dados reais), o que o
/// visualizador de documentos do Essencial faz — window.open de uma janela vazia, document.write do modelo nela e leitura dos dados do
/// documento em window.opener — e confere que a janela auxiliar (<see cref="JanelaPopupSite"/>) recebeu o pedido, preencheu o modelo com o
/// opener, fechou com window.close() e que a página de origem continuou a mesma. Entra no "ok" do --autoteste do build oficial.</summary>
internal static class AutotesteJanelas
{
    const string Nome = "Documento fictício 123";

    const string Pagina = """
        <!doctype html><html><head><meta charset="utf-8"><title>Origem PMVNI</title></head><body style="background:#183a4f"><p>Protocolo fictício</p>
        <script>
        window.documento = { nome: "Documento fictício 123", paginas: 3 };
        setTimeout(function () {
          var w = window.open("", "visualizador", "width=640,height=480");
          if (!w) { chrome.webview.postMessage(JSON.stringify({ erro: "window.open devolveu null" })); return; }
          w.document.write('<!doctype html><html><head><meta charset="utf-8"><title>Visualizador</title></head><body>'
            + '<p id="nome">{{DATA.DOCUMENTO.NOME}}</p><p id="paginas">{{paginas.total}}</p><script>'
            + 'var d = window.opener && window.opener.documento;'
            + 'if (d) { document.getElementById("nome").textContent = d.nome; document.getElementById("paginas").textContent = String(d.paginas); }'
            + '<\/script></body></html>');
          w.document.close();
          setTimeout(function () {
            var r = { nome: w.document.getElementById("nome").textContent, paginas: w.document.getElementById("paginas").textContent,
                      opener: w.opener === window, titulo: document.title };
            w.close();
            chrome.webview.postMessage(JSON.stringify(r));
          }, 800);
        }, 300);
        </script></body></html>
        """;

    static void ConferirRecorte(Border superficie)
    {
        var raio = GeometriaDoMotor.RaioSite.BottomLeft;
        if (superficie.ActualWidth <= 0 || superficie.ActualHeight <= 0 ||
            ElementCompositionPreview.GetElementVisual(superficie).Clip is not CompositionGeometricClip { Geometry: CompositionRoundedRectangleGeometry forma } ||
            Math.Abs(forma.Size.X - superficie.ActualWidth) > .1 || Math.Abs(forma.Size.Y - superficie.ActualHeight - raio) > .1 || Math.Abs(forma.Offset.Y + raio) > .1 ||
            Math.Abs(forma.CornerRadius.X - raio) > .1 || Math.Abs(forma.CornerRadius.Y - raio) > .1)
            throw new InvalidOperationException("O recorte do site não acompanhou a moldura.");
    }

    static bool ConferirDivisao(Border fundo, ElementTheme tema)
    {
        if (fundo.Background is not ImageBrush { ImageSource: WriteableBitmap { PixelHeight: 1 } linha } ||
            CorDeCabecalhoWeb.Tema(fundo.Background) != tema) return false;
        using var origem = linha.PixelBuffer.AsStream();
        var pixels = new byte[linha.PixelWidth * 4];
        origem.ReadExactly(pixels);
        int Cor(double x)
        {
            int i = 4 * (int)(linha.PixelWidth * x);
            return pixels[i + 2] << 16 | pixels[i + 1] << 8 | pixels[i];
        }
        return Cor(.1) == 0x183a4f && Cor(.9) == 0xffffff &&
            Cor(.5) == (tema == ElementTheme.Dark ? 0x183a4f : 0xffffff);
    }

    public static async Task<Dictionary<string, object?>> ConferirAsync(PaginaSites sites)
    {
        var r = new Dictionary<string, object?> { ["ok"] = false };
        Window? origem = null;
        try
        {
            origem = new Window { Title = "Autoteste das janelas dos sites" };
            var web = new WebView2();
            var area = new Grid();
            var fundo = new Border { CornerRadius = GeometriaDoMotor.RaioSite };
            var superficie = PaginaSites.EncaixarNaMoldura(area, web, fundo);
            origem.Content = area;
            try { origem.AppWindow.Resize(new Windows.Graphics.SizeInt32(480, 320)); } catch (Exception) { }
            App.MostrarJanela(origem);
            // O mesmo ambiente e o mesmo perfil dos sites (como no app de verdade).
            await web.EnsureCoreWebView2Async(await PaginaSites.Ambiente());
            var core = web.CoreWebView2;
            // Só exercitar "Sair" com o perfil descartável da validação, sem visitar os portais.
            var dados = Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR");
            if (Autoteste.Ativo && !string.IsNullOrWhiteSpace(dados) &&
                Path.GetFullPath(dados).StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) &&
                !Directory.Exists(Path.Combine(dados, "segredos")))
            {
                var gestor = core.CookieManager;
                var host = new Uri(Modulos.Endereco(Modulo.Gpi)).Host;
                gestor.AddOrUpdateCookie(gestor.CreateCookie("teste_saida", "1", host, "/"));
                gestor.AddOrUpdateCookie(gestor.CreateCookie("teste_compartilhado", "3", ".cloud.el.com.br", "/"));
                gestor.AddOrUpdateCookie(gestor.CreateCookie("teste_outro", "2", "outro.pmvni.invalid", "/"));
                var preparados = await gestor.GetCookiesAsync(null);
                if (!preparados.Any(c => c.Name == "teste_saida") || !preparados.Any(c => c.Name == "teste_outro"))
                    throw new InvalidOperationException("Não foi possível preparar a saída de teste.");
                await sites.SairAsync(Modulo.Gpi);
                var restantes = await gestor.GetCookiesAsync(null);
                if (sites.TemNavegadores || sites.Children.OfType<WebView2>().Any() || sites.Children.OfType<Border>().Any(b => b.Child is WebView2))
                    throw new InvalidOperationException("A saída sem site aberto deixou um navegador aberto.");
                if (restantes.Any(c => c.Name == "teste_saida"))
                    throw new InvalidOperationException("A saída sem site aberto deixou o cookie do site no perfil.");
                if (!restantes.Any(c => c.Name == "teste_outro"))
                    throw new InvalidOperationException("A saída sem site aberto removeu o cookie de outro domínio.");
                if (!restantes.Any(c => c.Name == "teste_compartilhado") || !CofreSites.Saiu(dados, Modulo.Gpi))
                    throw new InvalidOperationException("A saída local não preservou o domínio compartilhado ou a escolha de sair.");
            }
            var pedidos = 0;
            core.NewWindowRequested += (s, e) => { pedidos++; JanelaPopupSite.Atender(s, e, "Autoteste", ElementTheme.Default, null); };
            var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.WebMessageReceived += (_, e) => { try { resposta.TrySetResult(e.TryGetWebMessageAsString()); } catch (Exception x) { resposta.TrySetException(x); } };
            core.NavigateToString(Pagina);
            var texto = await resposta.Task.WaitAsync(TimeSpan.FromSeconds(40));
            var abertasDepoisDoPedido = JanelaPopupSite.Abertas;
            for (var i = 0; i < 60 && JanelaPopupSite.Abertas > 0; i++) await Task.Delay(100);
            using var d = JsonDocument.Parse(texto);
            var raiz = d.RootElement;
            string S(string p) => raiz.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var opener = raiz.TryGetProperty("opener", out var o) && o.ValueKind == JsonValueKind.True;
            var titulo = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("document.title")) ?? "";
            ConferirRecorte(superficie);
            if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
            {
                for (int i = 0; i < 30 && fundo.Background is null; i++) await Task.Delay(100);
                if (fundo.Background is not Microsoft.UI.Xaml.Media.SolidColorBrush { Color: { R: 24, G: 58, B: 79 } })
                    throw new InvalidOperationException("O prolongamento não recebeu a cor do topo do site.");
                // O segundo painel só surge depois da navegação, como no WhatsApp.
                await core.ExecuteScriptAsync("""
                    const direita = document.createElement('div');
                    direita.style.cssText = 'position:fixed;inset:0 0 0 30%;background:white';
                    document.body.append(direita);
                    """);
                CorDeCabecalhoWeb.Reamostrar(web);
                for (int i = 0; i < 40 && !ConferirDivisao(fundo, ElementTheme.Light); i++) await Task.Delay(100);
                if (!ConferirDivisao(fundo, ElementTheme.Light))
                    throw new InvalidOperationException("O cabeçalho não prolongou as duas cores do site.");
                await core.ExecuteScriptAsync("document.body.lastElementChild.style.left='70%'");
            }
            superficie.Width = 160;
            superficie.Height = 90;
            area.UpdateLayout();
            ConferirRecorte(superficie);
            if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
            {
                for (int i = 0; i < 40 && !ConferirDivisao(fundo, ElementTheme.Dark); i++) await Task.Delay(100);
                if (!ConferirDivisao(fundo, ElementTheme.Dark))
                    throw new InvalidOperationException("A extensão do cabeçalho não acompanhou o redimensionamento.");
            }
            superficie.Width = superficie.Height = double.NaN;
            area.UpdateLayout();
            await core.ExecuteScriptAsync("document.body.innerHTML='<input>'; document.querySelector('input').value='rascunho'");
            var ocupado = true;
            Task esperaAoFechar;
            using (var navegador = new NavegadorSite(web, () => ocupado, TimeSpan.FromMilliseconds(150)))
            {
                navegador.Exibir(false);
                await Task.Delay(400);
                if (core.IsSuspended) throw new InvalidOperationException("O site foi suspenso durante uma operação.");
                ocupado = false;
                navegador.Exibir(true, janelaVisivel: false);
                await Task.Delay(400);
                if (web.Visibility != Visibility.Collapsed || core.IsSuspended || FocoWeb.Tentar(web))
                    throw new InvalidOperationException("Ao minimizar, o site selecionado deve ficar oculto e sem foco, mas continuar ativo.");
                var antiga = navegador.VerificarMudancaAsync(ct => Task.Delay(Timeout.Infinite, ct));
                navegador.Exibir(false);
                await Task.Delay(400);
                if (core.IsSuspended) throw new InvalidOperationException("O site foi suspenso durante a verificação da rota.");
                await navegador.VerificarMudancaAsync(_ => Task.CompletedTask);
                await antiga.WaitAsync(TimeSpan.FromSeconds(2));
                for (var i = 0; i < 50 && !core.IsSuspended; i++) await Task.Delay(100);
                if (!core.IsSuspended || !navegador.Indisponivel) throw new InvalidOperationException("O site oculto não entrou em suspensão.");
                navegador.Exibir(true);
                if (navegador.Indisponivel || core.IsSuspended || await core.ExecuteScriptAsync("document.querySelector('input').value") != "\"rascunho\"")
                    throw new InvalidOperationException("O site não retomou o formulário preenchido.");
                ConferirRecorte(superficie);
                esperaAoFechar = navegador.VerificarMudancaAsync(ct => Task.Delay(Timeout.Infinite, ct));
            }
            await esperaAoFechar.WaitAsync(TimeSpan.FromSeconds(2));
            if (FocoWeb.Tentar(web)) throw new InvalidOperationException("O navegador fechado recebeu o foco.");
            PaginaSites.RetirarDaMoldura(area, web);
            if (area.Children.Contains(superficie) || superficie.Child is not null)
                throw new InvalidOperationException("Ao fechar o site, a superfície do navegador ficou na moldura.");
            r["recorte_dos_sites"] = true;
            r["pedidos_de_janela"] = pedidos;
            r["modelo_preenchido"] = S("nome") == Nome && S("paginas") == "3";
            r["texto_no_visualizador"] = S("nome");
            r["opener_preservado"] = opener;
            r["janela_fechou_com_window_close"] = JanelaPopupSite.Abertas == 0;
            r["janelas_abertas_no_pedido"] = abertasDepoisDoPedido;
            r["origem_intacta"] = titulo == "Origem PMVNI" && S("titulo") == "Origem PMVNI";
            if (raiz.TryGetProperty("erro", out var erro)) r["erro"] = erro.GetString();
            r["ok"] = pedidos == 1 && (bool)r["modelo_preenchido"]! && opener && JanelaPopupSite.Abertas == 0 && (bool)r["origem_intacta"]!;
        }
        catch (Exception e) { r["erro"] = e.GetType().Name + ": " + e.Message; }
        finally
        {
            JanelaPopupSite.FecharTodas();
            try { origem?.Close(); } catch (Exception) { }
        }
        return r;
    }
}
