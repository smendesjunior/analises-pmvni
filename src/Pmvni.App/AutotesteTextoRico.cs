using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O painel já pertence à janela de autoteste. Os pedidos e as respostas ficam nesta sessão.
    static async Task ConferirControlesTextoRicoAsync(StackPanel painel)
    {
        painel.Children.Clear();
        var pendente = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var chamadas = 0;
        var editor = new EditorTextoDespacho("Exigência", "Verdana", 10, 320, (80, 180), (600, 440),
            (pedido, _, _) =>
            {
                chamadas++;
                return pedido switch
                {
                    "Aguardar" => pendente.Task,
                    "Vazio" => Task.FromResult("| --- |"),
                    _ => Task.FromResult("Texto **revisado**.")
                };
            }, embutido: true);
        painel.Children.Add(editor.Painel);
        painel.UpdateLayout();
        await Task.Yield();
        editor.Carregar(TextoRico.DeTexto("Original."));
        T Controle<T>(string nome) where T : Control =>
            NosDe(editor.Painel).OfType<T>().Single(c => AutomationProperties.GetName(c) == nome);

        editor.SomenteLeitura = true;
        await editor.PedirIaParaCapturaAsync("Bloqueado");
        if (chamadas != 0 || Controle<Button>("Ajustar com IA").IsEnabled || Controle<ComboBox>("Tamanho da letra").IsEnabled)
            throw new InvalidOperationException("O despacho em somente leitura permitiu edição.");
        editor.SomenteLeitura = false;
        if (await editor.PedirIaParaCapturaAsync(" ") is null || chamadas != 0)
            throw new InvalidOperationException("O editor enviou uma instrução vazia.");
        if (await editor.PedirIaParaCapturaAsync("Vazio") is null || editor.TextoPuro != "Original.")
            throw new InvalidOperationException("Uma resposta sem texto substituiu o conteúdo.");

        await editor.PedirIaParaCapturaAsync("Revisar");
        var desfazerIa = Controle<Button>("Desfazer o ajuste da IA");
        var espera = editor.PedirIaParaCapturaAsync("Aguardar");
        if (desfazerIa.IsEnabled || !Controle<Button>("Cancelar o ajuste com IA").IsEnabled)
            throw new InvalidOperationException("Controles incorretos durante o segundo ajuste.");
        editor.SomenteLeitura = true;
        pendente.SetResult("Resultado tardio.");
        await espera;
        if (!editor.SomenteLeitura || editor.TextoPuro != "Texto revisado.")
            throw new InvalidOperationException("A conclusão da IA desfez o bloqueio ou alterou o despacho.");
        editor.SomenteLeitura = false;
        editor.Caixa.Document.Selection.SetRange(0, 5);
        editor.Caixa.Document.Selection.TypeText("Prazo");
        new ButtonAutomationPeer(desfazerIa).Invoke();
        await Task.Delay(60);
        if (editor.TextoPuro != "Prazo revisado.")
            throw new InvalidOperationException("Desfazer a IA apagou uma edição posterior.");

        editor.Caixa.Document.Selection.SetRange(0, 5);
        Controle<ComboBox>("Tamanho da letra").SelectedItem = "16";
        if (editor.Ler().Paragrafos[0].Trechos[0].TamanhoPt != 16)
            throw new InvalidOperationException("O menu não aplicou o tamanho na seleção.");
        new ButtonAutomationPeer(Controle<Button>("Limpar formatação")).Invoke();
        for (var i = 0; i < 40 && editor.Ler().Paragrafos[0].Trechos[0].TamanhoPt is not null; i++) await Task.Delay(25);
        if (editor.Ler().Paragrafos[0].Trechos[0].TamanhoPt is not null)
            throw new InvalidOperationException("Limpar formatação manteve o tamanho editado.");

        editor.Carregar(TextoRico.DeTexto(""));
        editor.InserirTabela(2, 3);
        if (editor.Ler().Paragrafos.SingleOrDefault(p => p.Tabela is not null)?.Tabela is not { Count: 2 } tabela ||
            tabela.Any(l => l.Count != 3))
            throw new InvalidOperationException("A tabela 2 × 3 não foi inserida no editor embutido. " + editor.TextoBruto);
    }
}
