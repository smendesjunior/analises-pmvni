using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Pmvni.App;
using Pmvni.Composicao.Web;
using Windows.Foundation;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class OrtografiaDespachoWebTestes
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task a_folha_confere_versao_coordenadas_e_trecho_do_menu_do_webview(double escala)
    {
        var pasta = Path.Combine(Ambiente.RaizRepositorio(), "src", "Pmvni.App", "Recursos");
        var html = await File.ReadAllTextAsync(Path.Combine(pasta, "despacho.html"));
        var motor = await File.ReadAllTextAsync(Path.Combine(pasta, "gramatica-despacho.js"));
        await using var host = await HostOculto.CriarAsync(1500, 1200);
        var fim = await host.ExecutarAsync(async core =>
        {
            var ambiente = core.Environment;
            var janela = CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)host.Janela);
            var ctl = await ambiente.CreateCoreWebView2ControllerAsync(janela, FabricaWebView2.OpcoesController(ambiente));
            try
            {
                ctl.ShouldDetectMonitorScaleChanges = false;
                ctl.RasterizationScale = escala;
                ctl.Bounds = new Rect(0, 0, 1500, 1200);
                ctl.IsVisible = true;
                var web = ctl.CoreWebView2;
                web.Settings.AreDefaultContextMenusEnabled = true;
                await web.AddScriptToExecuteOnDocumentCreatedAsync(motor);
                var pedido = new TaskCompletionSource<SugestoesDaFolha?>(TaskCreationOptions.RunContinuationsAsynchronously);
                web.ContextMenuRequested += (_, e) =>
                {
                    e.Handled = true;
                    var alvo = e.ContextMenuTarget;
                    // A geometria e o alvo vêm do Windows. Um rótulo fixo dispensa o dicionário do PC.
                    pedido.TrySetResult(OrtografiaDespacho.Responder(10, alvo.IsEditable, alvo.HasSelection,
                        alvo.HasSelection ? alvo.SelectionText : null, e.Location.X, e.Location.Y, ["resultado"]));
                };
                await HostOculto.NavegarAsync(web, () => web.NavigateToString(html), null);
                var configuracao = await web.ExecuteScriptAsync("(() => { try { return " + Preparar + "; } catch (e) {return String(e.stack || e);} })()");
                Assert.StartsWith("[", configuracao);
                var ponto = JsonSerializer.Deserialize<double[]>(configuracao);
                Assert.NotNull(ponto);
                Assert.Equal(3, ponto.Length);
                Assert.Equal(escala, ponto[2], 2);
                foreach (var tipo in new[] { "mousePressed", "mouseReleased" })
                    await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new
                    {
                        type = tipo, x = ponto[0], y = ponto[1], button = "right", buttons = tipo == "mousePressed" ? 2 : 0, clickCount = 1
                    }));
                var resposta = await pedido.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(resposta is not null, "O menu nativo precisa identificar a palavra no campo editável.");
                web.PostWebMessageAsJson(JsonSerializer.Serialize(resposta, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                for (var i = 0; i < 40; i++)
                {
                    if (await web.ExecuteScriptAsync("!!document.querySelector('#contexto .sugestao')") == "true") break;
                    await Task.Delay(50);
                }
                return await web.ExecuteScriptAsync("""
                    (() => {
                      const botao = document.querySelector('#contexto .sugestao');
                      if (!botao) return 'sem sugestão';
                      botao.click();
                      verificarGramatica();
                      return ativo.textContent + '|' + gram.achados.length;
                    })()
                    """);
            }
            finally { ctl.Close(); }
        });
        Assert.Equal("O resultado é válido à partir de hoje.|1", JsonSerializer.Deserialize<string>(fim));
    }

    const string Preparar = """
        (() => {
          modelo = {alturaPt:842, larguraPt:595, topoDoCorpoPt:60, margemDireitaPt:50, margemBaixoPt:50,
            margemEsquerdaPt:50, fonte:'Verdana', tamanhoPt:11, linhas:[], imagens:[], rodape:[]};
          moldura();
          const campo = {chave:'texto',rotulo:'Texto'}, formato = {antesPt:0,depoisPt:6,recuoEsquerdoPt:0,entrelinha:1,tamanhoPt:11};
          desenhar({versao:10,grupos:[{id:'teste',visivel:true,campos:[campo]}],
            paragrafos:[{grupo:'teste',formato,trechos:[{...campo,texto:'O resutado é válido à partir de hoje.',direto:true,curto:false,formatavel:true}]}]});
          escolher('texto');
          const n = document.createTreeWalker(ativo,NodeFilter.SHOW_TEXT).nextNode(), r = document.createRange();
          r.setStart(n,3); r.setEnd(n,7);
          getSelection().collapse(n,3);
          verificarGramatica();
          const b = r.getBoundingClientRect();
          return [b.left+b.width/2,b.top+b.height/2,devicePixelRatio];
        })()
        """;
}
