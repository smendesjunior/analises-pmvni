using Microsoft.Web.WebView2.Core;
using Pmvni.App;
using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Web.Testes;

public class LeituraEssencialTestes
{
    [Fact]
    public async Task consulta_retorna_apenas_um_booleano_e_respeita_edicao_espera_e_falha()
    {
        await using var host = await HostOculto.CriarAsync(640, 480);
        var resultado = await host.ExecutarAsync(async core =>
        {
            var ambiente = core.Environment;
            var janela = CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)host.Janela);
            var controller = await ambiente.CreateCoreWebView2ControllerAsync(janela, FabricaWebView2.OpcoesController(ambiente));
            try
            {
                var web = controller.CoreWebView2;
                const string html = "<main>Consulta offline</main><input value='teste'><div role='alert' hidden>Erro</div>";
                await HostOculto.NavegarAsync(web, () => web.NavigateToString(html), null);
                var respostas = new List<string>();
                foreach (var passo in new[] { "", "document.querySelector('input').focus();",
                    "document.activeElement.blur(); document.body.ariaBusy='true';",
                    "document.body.ariaBusy='false'; document.querySelector('div').hidden=false;",
                    "document.querySelector('div').hidden=true;", "document.body.replaceChildren();" })
                    respostas.Add(await web.ExecuteScriptAsync(passo + NavegacaoSite.VerificarLeitura));
                return string.Join(",", respostas);
            }
            finally { controller.Close(); }
        });
        Assert.Equal("true,false,false,false,true,false", resultado);
    }
}
