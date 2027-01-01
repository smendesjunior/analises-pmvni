using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Windows.Foundation;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class LayoutDespachoWebTestes
{
    [Fact]
    public async Task tabela_longa_respeita_as_margens_e_o_zoom_e_a_reducao_recompoe_a_folha()
    {
        var html = await File.ReadAllTextAsync(Path.Combine(Ambiente.RaizRepositorio(), "src", "Pmvni.App", "Recursos", "despacho.html"));
        await using var host = await HostOculto.CriarAsync(1100, 1000);
        var resultado = await host.ExecutarAsync(async core =>
        {
            // O controller do relatório só aceita a URL da sua sessão. O despacho usa outro, como na janela do Editor.
            var ambiente = core.Environment;
            var janela = CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)host.Janela);
            var controller = await ambiente.CreateCoreWebView2ControllerAsync(janela, FabricaWebView2.OpcoesController(ambiente));
            try
            {
                controller.ShouldDetectMonitorScaleChanges = false;
                controller.RasterizationScale = 1;
                controller.Bounds = new Rect(0, 0, 1100, 1000);
                controller.IsVisible = true;
                var web = controller.CoreWebView2;
                await HostOculto.NavegarAsync(web, () => web.NavigateToString(html), null);
                return await web.ExecuteScriptAsync(Conferir);
            }
            finally { controller.Close(); }
        });
        Assert.Equal("[]", resultado);
    }

    const string Conferir = """
        (() => {
          const falhas = [];
          try {
            modelo = { alturaPt:842, larguraPt:595, topoDoCorpoPt:90, margemDireitaPt:85, margemBaixoPt:71,
              margemEsquerdaPt:85, fonte:'Verdana', tamanhoPt:11, linhas:[], imagens:[], reservaAssinaturaPt:52,
              rodape:[{topoPt:794, alturaPt:15, alinhamento:'center', recuoEsquerdoPt:0, recuoDireitoPt:0,
                trechos:[{texto:'Rodapé de teste', tamanhoPt:10}]}] };
            moldura();
            const formato = { antesPt:0, depoisPt:8, recuoEsquerdoPt:0, entrelinha:1.15, tamanhoPt:11, alinhamento:'both' };
            const texto = (estilo, valor) => ({estilo, formato, trechos:[{texto:valor}]});
            const tabela = Array.from({length:50}, (_, i) =>
              Array.from({length:8}, (_, j) => [{texto:i || j ? 'ÁreaTotal' : 'Um\nDois'}]));
            const render = (longa, vazios = 1) => desenhar({versao:longa ? 1 : 2, grupos:[], paragrafos:[
              texto('Titulo','Título'),
              {estilo:'Corpo', formato, trechos:[{texto:'01. ', negrito:true},
                {chave:'exigencia:a:texto', texto:'Início', valor:'Início', direto:true, formatavel:true,
                  rico:[{trechos:[{texto:'Início'}]}, ...(longa ? [{tabela}] : [])]}]},
              texto('Data','Data'), ...Array.from({length:vazios}, () => texto('Vazio','')), texto('Assinatura','____________________'),
              texto('Assinatura','Profissional'), texto('Assinatura','Matrícula')]});
            render(true);
            const campo = fluxo.querySelector('[data-chave]'), trecho = ler(campo).find(p => p.tabela);
            if (trecho?.tabela.length !== 50 || trecho.tabela.some(l => l.length !== 8)) falhas.push('dimensões da tabela');
            if (trecho?.tabela[0][0].map(t => t.texto).join('') !== 'Um\nDois') falhas.push('quebra na célula');
            const folhasIniciais = totalPaginas;
            if (folhasIniciais < 2) falhas.push('tabela não paginada');
            let posicoes;
            for (const z of [1, 0.75, 1.4, 1]) {
              definirZoom(z);
              const ref = fluxo.getBoundingClientRect(), passo = modelo.alturaPt + VAO;
              const pontos = px => px / z / PX;
              const retangulos = [];
              const leitor = document.createTreeWalker(fluxo, NodeFilter.SHOW_TEXT), faixaTexto = document.createRange();
              while (leitor.nextNode()) {
                faixaTexto.selectNodeContents(leitor.currentNode);
                for (const r of faixaTexto.getClientRects()) {
                  const y = pontos(r.top - ref.top), x = pontos(r.left - ref.left);
                  if (y % passo < 89 || y % passo + pontos(r.height) > 772 || x < -1 || r.right > ref.right + 1)
                    falhas.push('texto fora da área em ' + z + ': ' + leitor.currentNode.data + ' (' + x + ', ' + y + ')');
                  retangulos.push([x,y]);
                }
              }
              const linha = campo.parentElement.firstElementChild.getBoundingClientRect();
              if (Math.abs(linha.top - campo.querySelector('span').getBoundingClientRect().top) > 2 * z)
                falhas.push('número separado da exigência');
              if (campo.querySelector('tr').getBoundingClientRect().height < 2 * 11 * PX * z) falhas.push('quebra invisível');
              if (fluxo.querySelector('.fecho').getClientRects().length !== 1) falhas.push('fecho dividido');
              if (totalPaginas !== folhasIniciais || folhas.querySelectorAll('.folha .decor').length !== folhasIniciais)
                falhas.push('páginas ou rodapés divergentes');
              if (posicoes && (posicoes.length !== retangulos.length || retangulos.some(([x,y], i) =>
                Math.abs(x - posicoes[i][0]) > 0.5 || Math.abs(y - posicoes[i][1]) > 0.5))) falhas.push('posição alterada em ' + z);
              posicoes ??= retangulos;
            }
            render(false);
            if (totalPaginas !== 1 || folhas.childElementCount !== 1 || fluxo.querySelector('table')) falhas.push('folha residual');
            for (const longa of [false, true]) for (const n of [0,1,2]) {
              render(longa, n);
              const fecho = fluxo.querySelector('.fecho');
              if (fecho.children.length !== 4 || Math.abs(fecho.firstElementChild.getBoundingClientRect().height - 52 * PX) > 1 ||
                fecho.getClientRects().length !== 1) falhas.push('reserva de assinatura divergente em ' + n + ' vazios');
            }
          } catch (e) { falhas.push(String(e)); }
          return falhas.slice(0,5);
        })()
        """;
}
