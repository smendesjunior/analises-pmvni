using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class FaixaDeOpcoes
{
    internal void ConferirFaixaWeb(DefinicaoFaixa f)
    {
        if (LinhaTopo.Visibility != Visibility.Collapsed || PainelComandos.Visibility != Visibility.Visible ||
            PainelComandos.BorderThickness.Top != 0 || AbaAtual != Faixas.NomePaginaInicial)
            throw new InvalidOperationException($"A faixa de {f.Modulo} deve mostrar somente a linha de comandos.");
        if (!Barra.PrimaryCommands.OfType<AppBarButton>().Select(b => b.Tag as string)
            .SequenceEqual(f.Abas[0].Comandos.Select(c => c.Id)))
            throw new InvalidOperationException($"Os comandos de navegação de {f.Modulo} mudaram.");
        if (!Barra.SecondaryCommands.OfType<AppBarButton>().Select(b => b.Tag as string)
            .SequenceEqual(f.Abas[^1].Comandos.Select(c => c.Id)))
            throw new InvalidOperationException($"A Ajuda de {f.Modulo} não está em Mais comandos.");
    }

    // Percorre os controles reais em uma faixa sem conexão com os módulos. Um clique em
    // Enviar, Excluir ou Imprimir só pode chegar ao coletor local deste teste.
    internal static async Task ConferirCliquesAsync()
    {
        var recebidos = new List<string>();
        var esperados = new List<string>();
        var opcoes = new List<(string Texto, string Valor, string Dica)>();
        int consultas = 0;
        var faixa = new FaixaDeOpcoes { ItensDinamicos = _ => { consultas++; return opcoes; } };
        faixa.ComandoInvocado += recebidos.Add;
        faixa.ItemDinamicoEscolhido += (menu, valor) => recebidos.Add(menu + "/" + valor);

        void Estado(string id, Control? controle)
        {
            if (controle is null || !Equals(controle.Tag, id))
                throw new InvalidOperationException($"Controle de {id} ausente ou trocado.");
            faixa.Habilitar(id, false);
            if (controle.IsEnabled) throw new InvalidOperationException($"Não desabilitou {id}.");
            faixa.Habilitar(id, true);
            if (!controle.IsEnabled) throw new InvalidOperationException($"Não reabilitou {id}.");
        }

        void Acionar(ComandoFaixa c, Control? controle)
        {
            Estado(c.Id, controle);
            if (c.Tipo == TipoComando.Menu)
            {
                if (controle is not Button { Flyout: MenuFlyout menu } || c.Itens is null)
                    throw new InvalidOperationException($"Itens incorretos no menu {c.Id}.");
                if (c.Itens.Count == 0)
                {
                    opcoes.Clear();
                    faixa.PreencherMenuDinamico(c.Id, menu);
                    if (menu.Items.Count != 1 || menu.Items[0].IsEnabled)
                        throw new InvalidOperationException($"Menu {c.Id} sem aviso de lista vazia.");
                    opcoes.Add(("Exemplo", "anterior", "Dados de teste"));
                    faixa.PreencherMenuDinamico(c.Id, menu);
                    var anterior = menu.Items[0];
                    faixa.PreencherMenuDinamico(c.Id, menu);
                    if (menu.Items[0] != anterior)
                        throw new InvalidOperationException($"Menu {c.Id} recriou o item sem alteração.");
                    // O mesmo rótulo pode apontar para outro documento após a troca de página.
                    opcoes[0] = ("Exemplo", c.Id + ".teste", "Dados de teste");
                    faixa.PreencherMenuDinamico(c.Id, menu);
                }
                if (menu.Items.Count != Math.Max(1, c.Itens.Count))
                    throw new InvalidOperationException($"Quantidade incorreta no menu {c.Id}.");
                for (int i = 0; i < menu.Items.Count; i++)
                {
                    var item = (MenuFlyoutItem)menu.Items[i];
                    if (c.Itens.Count == 0) esperados.Add(c.Id + "/" + c.Id + ".teste");
                    else
                    {
                        var id = c.Itens[i].Id;
                        Estado(id, item);
                        esperados.Add(id);
                    }
                    ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item)).Invoke();
                }
                return;
            }
            esperados.Add(c.Id);
            if (controle is AppBarToggleButton alternador)
                ((IToggleProvider)new ToggleButtonAutomationPeer(alternador)).Toggle();
            else
                ((IInvokeProvider)new ButtonAutomationPeer((Button)controle!)).Invoke();
        }

        var relatorios = Faixas.Para(Modulo.Relatorios);
        faixa.Montar(relatorios, relatorios.AbaPadrao);
        var editar = faixa.visiveis[ComandosApp.InicioEditarTexto];
        faixa.Montar(Faixas.Para(Modulo.Ajustes), 0);
        if (faixa.PainelComandos.Visibility != Microsoft.UI.Xaml.Visibility.Collapsed || faixa.Barra.IsOpen)
            throw new InvalidOperationException("Ajustes manteve comandos visíveis.");
        faixa.Habilitar(ComandosApp.InicioEditarTexto, false);
        faixa.Montar(relatorios, relatorios.AbaPadrao);
        if (!ReferenceEquals(editar, faixa.visiveis[ComandosApp.InicioEditarTexto]) || editar.IsEnabled ||
            faixa.PainelComandos.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
            throw new InvalidOperationException("A faixa perdeu a posição ou o estado dos comandos ao voltar.");
        faixa.Habilitar(ComandosApp.InicioEditarTexto, true);

        foreach (var modulo in Faixas.Disponiveis)
        {
            var f = Faixas.Para(modulo);
            for (int i = 0; i < f.Abas.Count; i++)
            {
                consultas = 0;
                faixa.Montar(f, i);
                if (f.SomenteComandos) faixa.ConferirFaixaWeb(f);
                else if (faixa.LinhaTopo.Visibility != Visibility.Visible || faixa.PainelComandos.BorderThickness.Top == 0 ||
                    (faixa.PainelComandos.Visibility == Visibility.Visible && faixa.Barra.SecondaryCommands.Count != 0))
                    throw new InvalidOperationException($"A faixa de {modulo} conservou o modo de navegação web.");
                if (consultas != 0)
                    throw new InvalidOperationException($"A aba {f.Abas[i].Nome} consultou um menu fechado.");
                esperados.Clear();
                recebidos.Clear();
                if (f.Primario is { } p) Acionar(p, faixa.primario);
                if (f.Secundario is { } s) Acionar(s, faixa.secundario);
                foreach (var c in f.Abas[i].Comandos)
                {
                    Control? controle = c.Id == ComandosApp.EmitirProcessoAprovado ? faixa.botaoEmissao :
                        faixa.visiveis.TryGetValue(c.Id, out var b) ? b : faixa.alternaveis.GetValueOrDefault(c.Id);
                    Acionar(c, controle);
                }
                await Task.Yield();
                if (!esperados.Order().SequenceEqual(recebidos.Order()))
                    throw new InvalidOperationException($"Cliques em {modulo} / {f.Abas[i].Nome}. " +
                        $"Faltaram {string.Join(", ", esperados.Except(recebidos))}. " +
                        $"Extras {string.Join(", ", recebidos.Except(esperados))}. " +
                        $"Esperados {esperados.Count}, recebidos {recebidos.Count}.");
            }
        }
    }
}
