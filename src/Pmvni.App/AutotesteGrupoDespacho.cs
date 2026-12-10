using Microsoft.UI.Xaml;
using Pmvni.Revisao;

namespace Pmvni.App;

internal static class AutotesteGrupoDespacho
{
    internal static async Task ConferirAsync()
    {
        var pagina = new PaginaNovoDespacho();
        var janela = new Window { Content = pagina, Title = "Autoteste do grupo do despacho" };
        try
        {
            janela.Activate();
            pagina.MostrarPasso(PassoNovoDespacho.Conteudo, false);
            await ConferirTextoRicoAsync(pagina);
        }
        finally
        {
            pagina.DocumentoEditavel.Close();
            janela.Close();
        }
    }

    static async Task ConferirTextoRicoAsync(PaginaNovoDespacho pagina)
    {
        const string chave = "exigencia:teste:texto";
        var rico = TextoRico.DeTexto("Texto original.");
        var layout = new LayoutDespacho(595, 842, 72, 72, 72, 72, "Verdana", 10, [], [], [], []);
        pagina.MostrarPrevia([new ParagrafoPrevia(rico.TextoPlano, EstiloPrevia.Corpo, null, chave, rico.TextoPlano)
            { Grupo = "exigencia:teste" }], layout);
        pagina.DescreverNaFolha = id => new GrupoDespacho(id, "Exigência", "Teste", true, null,
            [new CampoGrupo(chave, "Texto", TipoCampoGrupo.Rico, rico.TextoPlano, rico, null, false)]);
        bool pediuIa = false;
        pagina.PedirAIaNoEditor = (_, _, _, _) => { pediuIa = true; return Task.FromResult("Texto **revisado**."); };
        pagina.GrupoEditado += edicoes => rico = edicoes.Single().Rico!;
        var web = pagina.DocumentoEditavel;
        for (var i = 0; i < 160; i++)
        {
            if (web.CoreWebView2 is not null && await web.ExecuteScriptAsync("!!document.querySelector('[contenteditable=true]')") == "true") break;
            await Task.Delay(50);
        }
        web.Focus(FocusState.Programmatic);
        var ok = await web.ExecuteScriptAsync("""
            (() => {
                const el = document.querySelector('[contenteditable=true]');
                if (!el || el.textContent !== 'Texto original.') return false;
                el.focus();
                const r = document.createRange(); r.setStart(el.firstChild, 6); r.setEnd(el.firstChild, 14);
                getSelection().removeAllRanges(); getSelection().addRange(r);
                document.execCommand('insertText', false, 'conferido');
                return el.textContent === 'Texto conferido.' && document.activeElement === el;
            })()
            """);
        for (var i = 0; i < 50 && rico.TextoPlano != "Texto conferido."; i++) await Task.Delay(50);
        if (ok != "true" || rico.TextoPlano != "Texto conferido.") throw new InvalidOperationException("A edição na palavra não atualizou o rascunho.");
        await web.ExecuteScriptAsync("""
            (() => {
                const el = document.activeElement, r = document.createRange();
                r.selectNodeContents(el); getSelection().removeAllRanges(); getSelection().addRange(r);
                document.execCommand('foreColor', false, '#174c9b');
                gravar(el);
            })()
            """);
        for (var i = 0; i < 50 && !rico.Paragrafos.SelectMany(p => p.Trechos).Any(t => t.Cor == "174C9B"); i++) await Task.Delay(50);
        if (!rico.Paragrafos.SelectMany(p => p.Trechos).Any(t => t.Cor == "174C9B")) throw new InvalidOperationException("A cor da seleção não foi gravada.");
        await web.ExecuteScriptAsync("""
            (() => {
                const el = document.querySelector('[data-chave]');
                escolher(el.dataset.chave);
                getSelection().collapse(el, el.childNodes.length);
                document.querySelector('#instrucao').value = 'Reescreva';
                pedirIa();
            })()
            """);
        for (var i = 0; i < 80 && rico.TextoPlano != "Texto revisado."; i++) await Task.Delay(50);
        if (rico.TextoPlano != "Texto revisado." || !rico.Paragrafos.SelectMany(p => p.Trechos).Any(t => t.Negrito))
            throw new InvalidOperationException("A IA não aplicou o texto formatado na folha fictícia. Pedido recebido: " + pediuIa + ". Texto: " + rico + " / "
                + await web.ExecuteScriptAsync("[document.querySelector('[data-chave]').innerHTML,!!pendenteIA, typeof pedirIa,document.querySelector('#instrucao').value,ativo?.dataset.chave]"));
    }
}
