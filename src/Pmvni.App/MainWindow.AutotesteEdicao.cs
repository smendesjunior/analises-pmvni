using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Figuras;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Exercita os controles reais com callbacks locais. Não abre pacote nem usa um provedor de IA.
    async Task ConferirJanelasDeEdicaoAsync()
    {
        if (!Autoteste.Ativo || sessao is not null) throw new InvalidOperationException("O teste precisa de uma sessão isolada.");
        void Vinculos(Modulo modulo, params string[] esperados)
        {
            var comandos = Faixas.Comandos(Faixas.Para(modulo)).Select(c => c.Id).ToHashSet();
            foreach (var id in esperados)
                if (!comandos.Contains(id) || !manipuladores.ContainsKey(id))
                    throw new InvalidOperationException($"Ação de {modulo} sem botão ou manipulador: {id}");
        }
        Vinculos(Modulo.Relatorios, ComandosApp.ExibirPropriedades, ComandosApp.InicioEditarTexto,
            ComandosApp.InicioRestaurarOriginal, ComandosApp.FigurasEditar, ComandosApp.FigurasInserirRegiao,
            ComandosApp.FigurasExcluir, ComandosApp.RevisaoReauditar);
        Vinculos(Modulo.Despachos, ComandosApp.DespachosRascunhos, ComandosApp.DespachosAdicionarExigencia, ComandosApp.DespachosAbrir,
            ComandosApp.DespachosNovoCorrecao, ComandosApp.DespachosNovoGenerico);

        foreach (var largura in new[] { 280, LarguraEstreitaJanelaGrupo - 1, LarguraEstreitaJanelaGrupo, 720 })
        {
            EstreitarJanelaGrupo(largura);
            int fila = largura < LarguraEstreitaJanelaGrupo ? 1 : 0;
            if (Grid.GetRow(R.PropNoPdf) != fila || Grid.GetRow(R.JanelaGrupoRodapeBotoes) != fila ||
                Grid.GetColumnSpan(R.JanelaGrupoRodapeBotoes) != 1 + fila)
                throw new InvalidOperationException("Janela do grupo não acomodou as ações em " + largura);
        }
        EstreitarJanelaGrupo(R.JanelaGrupo.Width);
        await ConferirPranchaFicticiaAsync();

        var painel = new StackPanel { Width = 560 };
        var janela = new Window { Title = "Autoteste das ferramentas de edição", Content = painel };
        try
        {
            App.MostrarJanela(janela);
            await ConferirCampoFicticioAsync(painel);
            painel.Children.Clear();
            await ConferirAcoesEdificacoesAsync(painel);
            painel.Children.Clear();
            await ConferirDespachoFicticioAsync(painel);
            painel.Children.Clear();
            await ConferirControlesTextoRicoAsync(painel);
        }
        finally { janela.Close(); }
    }

    static async Task ConferirAcoesEdificacoesAsync(StackPanel painel)
    {
        var linha = new LinhaDeCampo("texto", "Texto no lugar da tabela", "", true, false);
        var acoes = AcoesDasEdificacoes(linha, true);
        painel.Children.Add(acoes);
        painel.Children.Add(linha);
        painel.UpdateLayout();
        var validacao = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        linha.AoValidar += (_, texto) => { validacao.TrySetResult(texto); return Task.CompletedTask; };
        async Task Conferir(string acao, string esperado)
        {
            var botao = acoes.Children.OfType<Button>().Single(b => Equals(b.Content, acao));
            // O WinUI entrega o clique e depois o TextChanged que habilita a ação inversa.
            for (var i = 0; i < 100 && !botao.IsEnabled; i++) await Task.Delay(20);
            if (!botao.IsEnabled) throw new InvalidOperationException($"O botão {acao} não foi habilitado.");
            validacao = new(TaskCreationOptions.RunContinuationsAsynchronously);
            new ButtonAutomationPeer(botao).Invoke();
            if (await validacao.Task.WaitAsync(TimeSpan.FromSeconds(5)) != esperado || linha.Caixa.Text != esperado)
                throw new InvalidOperationException($"O botão {acao} não validou o texto esperado.");
        }
        await Conferir("Sem edificação no lote", EdificacoesDoRelatorio.SemEdificacao);
        await Conferir("Usar tabela", "");
    }

    static async Task ConferirPranchaFicticiaAsync()
    {
        var prancha = new LinhaDeCampo("prancha", "Prancha", "", true, false);
        prancha.Mostrar("ARQ 01/03", false, null, false);
        var etiqueta = RecortePrancha.SugerirPrancha("arq 2-3.pdf");
        prancha.UsarMenu(["ARQ 01/03", etiqueta]);
        string? aplicada = null;
        prancha.AoValidar += (_, texto) => { aplicada = texto; return Task.CompletedTask; };
        prancha.Menu!.Text = etiqueta;
        await prancha.ValidarAsync();
        if (aplicada != "ARQ 02/03") throw new InvalidOperationException("A validação da prancha ignorou a escolha.");

        var area = RecortePdf.ParaRelatorio(300, 150, 100, 50, 400, 200, 960, 480, QualidadeRecorte.Impressao);
        if (area != new RecortePdf(240, 120, 480, 240, 2200, 1100) { Dpi = 440 }) throw new InvalidOperationException("Escala ou sentido do recorte incorreto.");
        var figura = new FiguraRevisao { Id = "fig_ficticia", Marcacoes = [
            new() { Id = "regiao", Tipo = TiposMarcacao.Regiao, Caixa = [.1, .2, .4, .6], Alvo = [.25, .4] },
            new() { Id = "seta", Tipo = TiposMarcacao.Seta, Alvo = [.65, .45] },
            new() { Id = "texto", Tipo = TiposMarcacao.Texto, Texto = "Nota", Posicao = [.5, .5] }
        ] };
        var copia = CamadaFiguras.Ler(CamadaFiguras.Escrever([figura])).Single();
        var formas = GeometriaFigura.Calcular(MedidasFigura.De((int)area.PixelsLargura, (int)area.PixelsAltura), CamadaFiguras.Desenho(copia));
        if (formas.Count != 3 || CamadaFiguras.Numeradas(copia).Count != 2 || copia.Buscar("texto")?.Texto != "Nota")
            throw new InvalidOperationException("O recorte perdeu marcações ou numerou o texto livre.");
    }

    async Task ConferirCampoFicticioAsync(StackPanel painel)
    {
        const string campo = "autoteste-titulo";
        var linha = new LinhaDeCampo(campo, "Título", "", true, true) { Width = 300 };
        linha.Mostrar("Antes", false, true, false);
        painel.Children.Add(linha);
        var grupoAnterior = grupoNaJanela;
        var visibilidade = R.JanelaGrupo.Visibility;
        try
        {
            grupoNaJanela = "autoteste";
            R.JanelaGrupo.Visibility = Visibility.Visible;
            camposNoPainel.Add(campo, new CampoNoPainel(linha, "Título", ""));
            var enviado = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            linha.AoPedirIa += async (chave, pedido) =>
            {
                await PedirIaParaCampoAsync(chave, linha, antes => Task.FromResult<string?>(antes == "Antes" ? "Depois" : null));
                enviado.TrySetResult(pedido);
            };
            painel.UpdateLayout();
            new ButtonAutomationPeer(linha.Ia).Invoke();
            await Task.Yield();
            painel.UpdateLayout();
            var melhorar = NosDe(linha).OfType<Button>().Single(b => Equals(b.Content, "Melhorar"));
            new ButtonAutomationPeer(melhorar).Invoke();
            var instrucao = await enviado.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (instrucao.Length == 0 || pendentes.Texto(campo) != "Depois" || linha.Caixa.Text != "Depois" || linha.Caixa.Tag as string != "Antes")
                throw new InvalidOperationException("A sugestão do grupo não permaneceu pendente até a validação.");
            string? validado = null;
            linha.AoValidar += (_, texto) => { validado = texto; return Task.CompletedTask; };
            await linha.ValidarAsync();
            if (validado != "Depois") throw new InvalidOperationException("A validação não recebeu o texto sugerido.");
            var atrasada = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pedido = PedirIaParaCampoAsync(campo, linha, _ => atrasada.Task);
            R.JanelaGrupo.Visibility = Visibility.Collapsed;
            atrasada.SetResult("Não aplicar");
            await pedido;
            if (linha.Caixa.Text != "Depois") throw new InvalidOperationException("Uma resposta atingiu o grupo já fechado.");
        }
        finally
        {
            camposNoPainel.Remove(campo);
            pendentes.Validado(campo);
            grupoNaJanela = grupoAnterior;
            R.JanelaGrupo.Visibility = visibilidade;
            AtualizarRodapeDaJanela();
        }
    }

    static async Task ConferirDespachoFicticioAsync(StackPanel painel)
    {
        var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var chamadas = 0;
        var editor = new EditorTextoDespacho("Exigência", "Verdana", 10, 500, (80, 180), (600, 440),
            (_, _, _) => ++chamadas == 1 ? resposta.Task : Task.FromResult("Texto **conferido**."), embutido: true);
        painel.Children.Add(editor.Painel);
        painel.UpdateLayout();
        editor.Carregar(TextoRico.DeTexto("Original."));
        var cancelado = editor.PedirIaParaCapturaAsync("Revisar");
        if (!editor.AguardandoIa || !editor.SomenteLeitura) throw new InvalidOperationException("O despacho permitiu edição durante o ajuste.");
        editor.CancelarIa();
        resposta.SetResult("Não aplicar.");
        await cancelado;
        if (editor.TextoPuro != "Original." || editor.AguardandoIa || editor.SomenteLeitura)
            throw new InvalidOperationException("Cancelar o ajuste alterou o despacho ou deixou a caixa bloqueada.");
        var erro = await editor.PedirIaParaCapturaAsync("Destacar a revisão");
        if (erro is not null || editor.TextoPuro != "Texto conferido." || !editor.Ler().Paragrafos.SelectMany(p => p.Trechos).Any(t => t.Negrito))
            throw new InvalidOperationException("A revisão fictícia perdeu o texto ou a formatação. " + erro);
        painel.UpdateLayout();
        var desfazer = NosDe(editor.Painel).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Desfazer o ajuste da IA");
        new ButtonAutomationPeer(desfazer).Invoke();
        for (var i = 0; i < 40 && editor.TextoPuro != "Original."; i++) await Task.Delay(25);
        if (editor.TextoPuro != "Original." || chamadas != 2) throw new InvalidOperationException("Desfazer a IA não restaurou a exigência.");
    }
}
