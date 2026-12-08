using Microsoft.UI.Xaml;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Executa a edição da janela sobre uma cópia de um relatório de teste no modo --captura.</summary>
public sealed partial class MainWindow
{
    async Task ConferirJanelaRelatorioAsync(string pasta)
    {
        var json = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_DADOS")
            ?? throw new InvalidOperationException("Informe o caminho do dados.json fictício em PMVNI_CAPTURA_DADOS.");
        var pacote = Path.Combine(pasta, "janela-relatorio.rpmvni");
        if (!await ImportarParaAsync(json, pacote) || sessao is not { } s)
            throw new InvalidOperationException("O relatório de teste não abriu: " + InfoMensagemAtual.Message);
        var item = itensNavegacao.First(i => !i.Secao && i.Ref is not null && s.Revisao.Projeto.Item(i.Ref)?.Incluido == true).Ref!;
        const string campo = "titulo";
        await SelecionarAsync(item);
        AbrirJanelaGrupo(campo);
        LinhaDeCampo Linha() => camposNoPainel[campo].Linha;
        var original = Linha().Caixa.Text;
        var linha = Linha();
        linha.Caixa.Focus(FocusState.Programmatic);
        var resposta = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pedido = PedirIaParaCampoAsync(campo, linha, _ => resposta.Task);
        // Uma atualização da mesma janela pode recriar os controles enquanto o agente trabalha.
        assinaturaCampos = "";
        AtualizarPropriedades();
        const string revisado = "Conferência do projeto";
        resposta.SetResult(revisado);
        await pedido;
        if (Linha().Caixa.Text != revisado || !pendentes.Pendente(campo))
            throw new InvalidOperationException("A sugestão de IA não chegou à caixa recriada.");
        await Linha().ValidarAsync();
        string? Gravado() => DadosEfetivos.TextoEfetivo(sessao!.Revisao.Projeto, sessao.Revisao.Projeto.Item(item)!, campo);
        if (Gravado() != revisado) throw new InvalidOperationException("O ✓ não aplicou a sugestão: " + string.Join(" ", ultimosErros));
        await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
        if (Linha().Caixa.Text != original) throw new InvalidOperationException("Desfazer não restaurou o texto na caixa.");
        await ExecutarComandoAsync(ComandosApp.EditarRefazer);
        if (Linha().Caixa.Text != revisado) throw new InvalidOperationException("Refazer não restaurou o texto ajustado.");
        await SalvarAsync();
        if (!await FecharSessaoAsync() || !await AbrirPacoteAsync(pacote)) throw new InvalidOperationException("Falha ao reabrir o pacote de teste.");
        await SelecionarAsync(item);
        AbrirJanelaGrupo(campo);
        if (Gravado() != revisado || Linha().Caixa.Text != revisado) throw new InvalidOperationException("O ajuste da IA não sobreviveu à reabertura.");
        resposta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pedido = PedirIaParaCampoAsync(campo, Linha(), _ => resposta.Task);
        Linha().Caixa.Text = "Texto em digitação";
        resposta.SetResult("Resposta atrasada");
        await pedido;
        if (Linha().Caixa.Text != "Texto em digitação") throw new InvalidOperationException("A resposta atrasada apagou a digitação.");
        await File.WriteAllTextAsync(Path.Combine(pasta, "janela-relatorio.ok"), "Ajuste, validação, histórico, reabertura e edição concorrente conferidos.");
    }
}
