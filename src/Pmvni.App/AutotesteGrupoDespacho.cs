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
            // Aguarda a janela obter o primeiro tamanho antes de medir o espaço da folha.
            for (int i = 0; i < 60 && (!pagina.IsLoaded || pagina.ActualWidth == 0); i++) await Task.Delay(25);
            pagina.UpdateLayout();
            var inicio = pagina.AreaPrevia.TransformToVisual(pagina).TransformPoint(default).Y;
            pagina.MostrarRecuperacao(DateTimeOffset.Now);
            pagina.UpdateLayout();
            var aviso = pagina.AvisoRecuperado;
            if (!aviso.IsOpen || !aviso.IsClosable || !NaLateral(aviso) || pagina.AvisoMensagem.IsOpen ||
                pagina.AreaPrevia.TransformToVisual(pagina).TransformPoint(default).Y != inicio)
                throw new InvalidOperationException("O aviso do rascunho deve ficar na lateral da edição.");
            pagina.MostrarRecuperacao(null);
            if (aviso.IsOpen) throw new InvalidOperationException("O aviso continuou aberto sem rascunho.");
            bool NaLateral(FrameworkElement filho)
            {
                while (filho.Parent is FrameworkElement pai && pai != pagina.PainelEdicao) filho = pai;
                return filho.Parent == pagina.PainelEdicao && Microsoft.UI.Xaml.Controls.Grid.GetColumn(filho) == 1;
            }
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
        var cancelou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pagina.InstruirDocumento = instrucao =>
        {
            pagina.EstadoInstrucao(true);
            documento.TrySetResult(instrucao);
            return Task.CompletedTask;
        };
        pagina.CancelarInstrucao += () => { pagina.EstadoInstrucao(false); cancelou.TrySetResult(); };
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
        await EsperarNaFolhaAsync("document.querySelector('#instrucaoDocumento').disabled && !document.querySelector('#aplicarDocumento').disabled",
            "O despacho inteiro não permitiu cancelar a instrução pela faixa.");
        await web.ExecuteScriptAsync("document.querySelector('#aplicarDocumento').click()");
        await cancelou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await EsperarNaFolhaAsync("!document.querySelector('#instrucaoDocumento').disabled",
            "O comando do despacho inteiro não foi reativado após cancelar.");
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

        async Task EsperarNaFolhaAsync(string condicao, string erro)
        {
            for (var i = 0; i < 100; i++)
            {
                if (await web.ExecuteScriptAsync(condicao) == "true") return;
                await Task.Delay(25);
            }
            throw new InvalidOperationException(erro);
        }

        async Task<(CancellationToken Token, TaskCompletionSource<string> Resposta)> IniciarConsultaAsync()
        {
            var iniciou = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            pagina.PedirAIaNoEditor = (_, _, _, ct) => { iniciou.TrySetResult(ct); return resposta.Task; };
            await web.ExecuteScriptAsync("""
                (() => {
                    document.querySelector('#instrucao').value = 'Revisar o trecho fictício';
                    document.querySelector('#pedir').click();
                })()
                """);
            return (await iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5)), resposta);
        }

        const string livre = "!pendenteIA && document.querySelector('#pedir').textContent === 'Aplicar'";
        var primeira = await IniciarConsultaAsync();
        await web.ExecuteScriptAsync("document.querySelector('#pedir').click()");
        await EsperarNaFolhaAsync(livre, "O botão de IA continuou bloqueado aguardando a resposta já cancelada.");
        if (!primeira.Token.IsCancellationRequested || pagina.GrupoAguardandoIa)
            throw new InvalidOperationException("A folha não cancelou o ajuste do trecho.");

        // O primeiro provedor ainda não terminou. Sua resposta não deve interferir no próximo pedido.
        var segunda = await IniciarConsultaAsync();
        primeira.Resposta.SetResult("Resposta tardia.");
        await Task.Yield();
        if (!pagina.GrupoAguardandoIa || await web.ExecuteScriptAsync("!!pendenteIA") != "true" || rico.TextoPlano != "Texto revisado.")
            throw new InvalidOperationException("O fim do pedido cancelado interferiu na consulta seguinte.");
        await web.ExecuteScriptAsync("ativo.textContent = 'Edição preservada.'; gravar(ativo);");
        segunda.Resposta.SetResult("Não substituir a digitação.");
        await EsperarNaFolhaAsync(livre, "A segunda consulta não terminou.");
        if (rico.TextoPlano != "Edição preservada." || await web.ExecuteScriptAsync("ativo.textContent === 'Edição preservada.'") != "true")
            throw new InvalidOperationException("A resposta apagou a edição feita durante o pedido.");

        var vazia = await IniciarConsultaAsync();
        vazia.Resposta.SetResult("| --- |");
        await EsperarNaFolhaAsync(livre, "A resposta vazia travou a IA.");
        if (rico.TextoPlano != "Edição preservada." || !pagina.AvisoMensagem.IsOpen)
            throw new InvalidOperationException("Uma resposta sem texto substituiu o trecho ou não informou o problema.");

        var anterior = await IniciarConsultaAsync();
        pagina.OcultarDocumento();
        if (!anterior.Token.IsCancellationRequested || pagina.GrupoAguardandoIa)
            throw new InvalidOperationException("A troca de documento manteve uma consulta ativa.");
        anterior.Resposta.SetResult("Texto do documento anterior.");

        // A chave do grupo é o título. Depois da primeira confirmação o segundo ajuste precisa usar a chave nova.
        void MostrarTitulo(string titulo)
        {
            var chaveTitulo = "grupo:" + titulo;
            pagina.MostrarPrevia([new ParagrafoPrevia(titulo, EstiloPrevia.Grupo, null, chaveTitulo, titulo)
                { Grupo = GruposDespacho.Titulo(titulo) }], layout);
        }
        pagina.DescreverNaFolha = null;
        pagina.GrupoEditado += edicoes => MostrarTitulo(edicoes.Single().Texto);
        MostrarTitulo("Antes");
        await EsperarNaFolhaAsync("!!buscar('grupo:Antes')", "O título fictício não foi exibido.");
        await web.ExecuteScriptAsync("escolher('grupo:Antes'); ativo.textContent = 'Depois'; gravar(ativo);");
        await pagina.ConcluirDigitacaoAsync();
        await EsperarNaFolhaAsync("ativo?.dataset.chave === 'grupo:Depois'", "A troca do título perdeu a seleção do grupo.");
        await web.ExecuteScriptAsync("ativo.textContent = 'Final'; gravar(ativo); ativo.blur();");
        await EsperarNaFolhaAsync("!!buscar('grupo:Final')", "Ao perder o foco, o título não foi atualizado.");
        if (rico.TextoPlano != "Final") throw new InvalidOperationException("O título salvo na folha diverge do rascunho.");
    }
}
