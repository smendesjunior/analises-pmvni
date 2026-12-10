using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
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
        var vizinho = camposNoPainel.First(par => par.Key != campo);
        var salvo = vizinho.Value.Caixa.Text;
        const string textoVizinho = "Medida ainda em revisão: 3,25 m.";
        vizinho.Value.Caixa.Text = textoVizinho;
        var prompt = PromptDoCampo(s.Revisao.Projeto, item, campo, "Conferir título", original);
        using var dados = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]);
        var contexto = dados.RootElement.GetProperty("contexto");
        if (string.IsNullOrWhiteSpace(R.PropTitulo.Text) || contexto.GetProperty("titulo").GetString() != R.PropTitulo.Text ||
            !contexto.GetProperty("campos_relacionados").EnumerateArray().Any(c =>
                c.GetProperty("chave").GetString() == vizinho.Key && c.GetProperty("texto").GetString() == textoVizinho))
            throw new InvalidOperationException("O pedido perdeu o título do grupo ou a edição atual de um campo vizinho.");
        vizinho.Value.Caixa.Text = salvo;
        await ConferirAcoesDaLinhaAsync();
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
    async Task ConferirAcoesDaLinhaAsync()
    {
        var linha = new LinhaDeCampo("teste", "Título extenso para conferir a quebra do cabeçalho da janela", "", true, true)
            { Width = 270 };
        R.PropCampos.Children.Insert(0, linha);
        try
        {
            linha.Mostrar("Texto fictício", true, true, true);
            R.PropCampos.UpdateLayout();
            double Topo(FrameworkElement controle) => controle.TransformToVisual(linha).TransformPoint(default).Y;
            if (linha.Caixa.ActualWidth <= 0 || new FrameworkElement[] { linha.Validar, linha.Ia, linha.Visivel! }
                .Any(controle => Math.Abs(Topo(controle) - Topo(linha.Caixa)) > 1))
                throw new InvalidOperationException("As ações não acompanharam a caixa após a quebra do cabeçalho.");
            var enviado = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            linha.AoPedirIa += (_, instrucao) => { enviado.TrySetResult(instrucao); return Task.CompletedTask; };
            new ButtonAutomationPeer(linha.Ia).Invoke();
            R.PropCampos.UpdateLayout();
            var melhorar = NosDe(linha).OfType<Button>().Single(b => Equals(b.Content, "Melhorar"));
            new ButtonAutomationPeer(melhorar).Invoke();
            var instrucao = await enviado.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (!instrucao.Contains("infinitivo") || !instrucao.Contains("linguagem simples"))
                throw new InvalidOperationException("Melhorar sem instrução não iniciou a revisão geral do texto.");
        }
        finally { R.PropCampos.Children.Remove(linha); }
    }

}
