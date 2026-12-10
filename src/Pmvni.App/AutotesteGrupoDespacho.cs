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
            var valor = "GRUPO A";
            const string chave = "exigencia:teste:grupo";
            pagina.DescreverGrupo = id => new GrupoDespacho(id, "Exigência", "Teste", true, null,
                [new CampoGrupo(chave, "Grupo", TipoCampoGrupo.Linha, valor, null, null, false)]);
            pagina.GrupoEditado += edicoes =>
            {
                valor = edicoes.Single().Texto;
                pagina.AtualizarJanelaGrupo();
            };
            pagina.AbrirGrupo("exigencia:teste", chave);
            var linha = pagina.GrupoCampos.Children.OfType<LinhaDeCampo>().Single();
            linha.Caixa.Text = "GRUPO B";
            await linha.ValidarAsync();
            if (valor != "GRUPO B") throw new InvalidOperationException("O primeiro ✓ do grupo não gravou a edição.");
            linha.Caixa.Text = "GRUPO A";
            await linha.ValidarAsync();
            if (valor != "GRUPO A") throw new InvalidOperationException("O segundo ✓ do grupo não restaurou o texto inicial.");

            valor = "GRUPO C";
            pagina.AtualizarJanelaGrupo();
            if (linha.Caixa.Text != valor) throw new InvalidOperationException("O campo sem pendência não acompanhou a mudança do rascunho.");
            linha.Caixa.Text = "PENDENTE";
            valor = "GRUPO D";
            pagina.AtualizarJanelaGrupo();
            if (linha.Caixa.Text != "PENDENTE") throw new InvalidOperationException("A atualização do grupo perdeu a digitação pendente.");
            pagina.FecharJanelaGrupo();
            await ConferirTextoRicoAsync(pagina);
        }
        finally
        {
            pagina.FecharJanelaGrupo();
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
        pagina.DescreverGrupo = id => new GrupoDespacho(id, "Exigência", "Teste", true, null,
            [new CampoGrupo(chave, "Texto", TipoCampoGrupo.Rico, rico.TextoPlano, rico, null, false)]);
        var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        pagina.PedirAIaNoEditor = (_, _, _, _) => resposta.Task;
        pagina.GrupoEditado += edicoes => rico = edicoes.Single().Rico!;
        async Task<EditorTextoDespacho> Abrir()
        {
            pagina.AbrirGrupo("exigencia:teste", chave);
            pagina.UpdateLayout();
            var editor = pagina.EditorDaJanela!;
            for (var i = 0; i < 60 && (!editor.Caixa.IsLoaded || editor.TextoPuro != rico.TextoPlano); i++) await Task.Delay(50);
            if (pagina.Folhas.Children.Count == 0 || pagina.CampoAdicional.Content is not null || !editor.Caixa.IsLoaded)
                throw new InvalidOperationException("O campo de texto deve estar carregado na folha do despacho.");
            if (editor.TextoPuro != rico.TextoPlano) throw new InvalidOperationException("O texto da exigência não apareceu ao abrir a janela.");
            return editor;
        }
        var editor = await Abrir();
        var ajuste = editor.PedirIaParaCapturaAsync("Reescreva a exigência.");
        resposta.SetResult("Texto **revisado**.");
        if (await ajuste is { } falha) throw new InvalidOperationException(falha);
        editor.ConfirmarParaCaptura();
        if (rico.TextoPlano != "Texto revisado." || !rico.Paragrafos.SelectMany(p => p.Trechos).Any(t => t.Negrito))
            throw new InvalidOperationException("Concluir não guardou a resposta formatada da IA.");
        editor = await Abrir();
        editor.Caixa.Document.Selection.SetRange(6, 14);
        resposta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var parcial = editor.PedirIaParaCapturaAsync("Corrija só a seleção.");
        resposta.SetResult("**corrigido**");
        if (await parcial is not null || editor.TextoPuro != "Texto corrigido.")
            throw new InvalidOperationException("A edição da seleção alterou o texto ao redor: " + editor.TextoPuro);
        editor.Carregar(rico);
        resposta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ajuste = editor.PedirIaParaCapturaAsync("Ajuste novamente.");
        rico = TextoRico.DeTexto("Edição concorrente.");
        pagina.AtualizarJanelaGrupo();
        resposta.SetResult("Resposta antiga.");
        if (await ajuste is null || editor.TextoPuro != rico.TextoPlano)
            throw new InvalidOperationException("Uma resposta atrasada substituiu a edição mais recente.");
    }
}
