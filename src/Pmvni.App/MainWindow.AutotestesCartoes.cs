using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConferirCartoesIniciaisAsync()
    {
        var anterior = moduloAtual;
        await tarefaDosModelos;
        var modelosOriginais = modelos;
        try
        {
            // O perfil de teste não precisa do kit. Habilitar os cartões pela mesma regra do menu.
            modelos = new ModelosDisponiveis(RegistroModelos.TiposEmitidos
                .Select(t => new ModeloDespacho(t, "teste", "", "", "", 1, "")).ToList(), new Dictionary<TipoDespacho, string>());
            await MudarModuloAsync(Modulo.Despachos);
            AtualizarComandosNovoDespacho();
            await ConferirCartoesAsync(PaginaDeDespachos.Vazio,
            [
                ComandosApp.DespachosNovoCorrecao, ComandosApp.DespachosNovoAprovacao, ComandosApp.DespachosNovoEntrega,
                ComandosApp.DespachosNovoDevolucao, ComandosApp.DespachosNovoGenerico, ComandosApp.ModuloProcessos,
            ]);

            await MudarModuloAsync(Modulo.Relatorios);
            const string recente = @"Exemplo\Relatorio_1234_2026.rpmvni";
            R.TextoVazio.DefinirRecentes([(Path.GetFileName(recente), recente)]);
            await ConferirCartoesAsync(R.TextoVazio,
            [
                ComandosApp.RelatoriosNovo, ComandosApp.ArquivoAbrir, ComandosApp.ArquivoImportar,
                ComandosApp.RelatoriosComparar, ComandosApp.EmitirProcessoAprovado, ComandosApp.ProjetosAprovados,
                "recente:" + recente,
            ]);
        }
        finally
        {
            modelos = modelosOriginais;
            MostrarRecentesConferidos();
            await MudarModuloAsync(anterior);
        }
    }

    async Task ConferirCartoesAsync(TelaInicial tela, string[] esperados)
    {
        var botoes = tela.Clicaveis.ToArray();
        if (botoes.Length != esperados.Length)
            throw new InvalidOperationException($"{tela.TextoTitulo}: esperava {esperados.Length} ações, encontrei {botoes.Length}.");
        for (int i = 0; i < 80; i++)
        {
            Raiz.UpdateLayout();
            if (botoes.All(b => b.IsLoaded && b.ActualWidth > 0 && b.ActualHeight > 0)) break;
            await Task.Delay(25);
        }

        // Testar o Click, a assinatura da janela, a fila e a habilitação da faixa. Só a ação
        // final é trocada por um coletor. O recente tem rota própria, sem comando na faixa.
        var recebidos = new List<string>();
        var originais = manipuladores.ToArray();
        var interceptar = tela.Interceptar;
        try
        {
            foreach (var (id, _) in originais)
                manipuladores[id] = () => { recebidos.Add(id); return Task.CompletedTask; };
            var arvore = NosDe(tela).OfType<Button>().ToHashSet();
            foreach (var (botao, esperado) in botoes.Zip(esperados))
            {
                if (!arvore.Contains(botao) || !botao.IsLoaded || !botao.IsEnabled || !botao.IsHitTestVisible ||
                    botao.ActualWidth <= 0 || botao.ActualHeight <= 0)
                    throw new InvalidOperationException($"Cartão sem interação: {esperado}.");

                // O atalho no rodapé é um botão comum. Cartões e recentes devem
                // manter o texto e a sombra no lugar inclusive na inversão rápida.
                var cartao = !ReferenceEquals(botao, tela.FindName("BotaoRodape"));
                var raiz = (FrameworkElement)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(botao, 0);
                if (cartao && (Movimento.GetPressao(botao) || !Movimento.GetTransicaoFundo(raiz)))
                    throw new InvalidOperationException($"Realce incorreto em {esperado}.");
                var posicao = raiz.Translation;
                var tamanho = raiz.ActualSize;
                void Estado(string nome, bool pressionado, bool sobre)
                {
                    if (!VisualStateManager.GoToState(botao, nome, false) ||
                        (!cartao && !Movimento.AplicarEscalaBotao(botao, pressionado, sobre)))
                        throw new InvalidOperationException($"Falha na animação de {esperado} em {nome}.");
                    if (cartao && (raiz.Scale != System.Numerics.Vector3.One || raiz.Translation != posicao ||
                        raiz.ActualSize != tamanho || Movimento.EscalaDestino(botao) != 1))
                        throw new InvalidOperationException($"O cartão {esperado} se moveu em {nome}.");
                }
                Estado("PointerOver", false, true);
                Estado("Normal", false, false);
                Estado("PointerOver", false, true);
                Estado("Pressed", true, true);
                Estado("PointerOver", false, true);
                tela.Interceptar = tela.ListaRecentes.Children.Contains(botao) ? recebidos.Add : null;
                recebidos.Clear();
                ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
                await Task.Yield();
                for (int i = 0; i < 40 && recebidos.Count == 0; i++) await Task.Delay(25);
                Estado("Normal", false, false);
                if (recebidos.Count != 1 || recebidos[0] != esperado)
                    throw new InvalidOperationException($"Clique em {esperado}: recebeu [{string.Join(", ", recebidos)}].");
            }
        }
        finally
        {
            tela.Interceptar = interceptar;
            foreach (var (id, acao) in originais) manipuladores[id] = acao;
        }
    }
}
