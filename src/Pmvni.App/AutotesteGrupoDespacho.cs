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
        // Aciona os dois escopos pelos controles da folha, usando somente respostas locais.
        var documento = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        pagina.InstruirDocumento = instrucao => { documento.TrySetResult(instrucao); return Task.CompletedTask; };
        await web.ExecuteScriptAsync("""
            (() => {
                const escopo = document.querySelector('#escopo');
                escopo.value = 'documento';
                escopo.dispatchEvent(new Event('change'));
                document.querySelector('#instrucaoDocumento').value = 'Conferir documento fictício';
                document.querySelector('#aplicarDocumento').click();
            })()
            """);
        if (await documento.Task.WaitAsync(TimeSpan.FromSeconds(5)) != "Conferir documento fictício")
            throw new InvalidOperationException("O pedido do despacho inteiro perdeu a instrução.");
        await web.ExecuteScriptAsync("""
            (() => {
                const el = document.querySelector('[data-chave]');
                escolher(el.dataset.chave);
                getSelection().collapse(el, el.childNodes.length);
                const escopo = document.querySelector('#escopo');
                escopo.value = 'trecho';
                escopo.dispatchEvent(new Event('change'));
                document.querySelector('#instrucao').value = 'Reescreva';
                document.querySelector('#pedir').click();
            })()
            """);
        for (var i = 0; i < 80 && rico.TextoPlano != "Texto revisado."; i++) await Task.Delay(50);
        if (rico.TextoPlano != "Texto revisado." || !rico.Paragrafos.SelectMany(p => p.Trechos).Any(t => t.Negrito))
            throw new InvalidOperationException("A IA não aplicou o texto formatado na folha fictícia. Pedido recebido: " + pediuIa + ". Texto: " + rico + " / "
                + await web.ExecuteScriptAsync("[document.querySelector('[data-chave]').innerHTML,!!pendenteIA, typeof pedirIa,document.querySelector('#instrucao').value,ativo?.dataset.chave]"));

        var iniciou = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        pagina.PedirAIaNoEditor = (_, _, _, ct) => { iniciou.TrySetResult(ct); return resposta.Task; };
        await web.ExecuteScriptAsync("""
            (() => {
                document.querySelector('#instrucao').value = 'Cancelar esta solicitação';
                document.querySelector('#pedir').click();
            })()
            """);
        var token = await iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await web.ExecuteScriptAsync("document.querySelector('#pedir').click()");
        for (var i = 0; i < 60 && !token.IsCancellationRequested; i++) await Task.Delay(25);
        resposta.SetResult("Resposta tardia.");
        for (var i = 0; i < 60; i++)
        {
            if (await web.ExecuteScriptAsync("!pendenteIA && document.querySelector('#pedir').textContent === 'Aplicar'") == "true")
            {
                if (token.IsCancellationRequested && rico.TextoPlano == "Texto revisado.") return;
                throw new InvalidOperationException("O despacho recebeu uma resposta cancelada ou deixou de cancelar a consulta.");
            }
            await Task.Delay(25);
        }
        throw new InvalidOperationException("O comando de IA do despacho não foi reativado após o cancelamento.");
    }
}
