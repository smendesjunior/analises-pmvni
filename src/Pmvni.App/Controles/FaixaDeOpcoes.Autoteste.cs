using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class FaixaDeOpcoes
{
    // Percorre os controles reais em uma faixa sem conexão com os módulos. Um clique em
    // Enviar, Excluir ou Imprimir só pode chegar ao coletor local deste teste.
    internal static async Task ConferirCliquesAsync()
    {
        var recebidos = new List<string>();
        var esperados = new List<string>();
        var faixa = new FaixaDeOpcoes { ItensDinamicos = id => [("Exemplo", id + ".teste", "Dados de teste")] };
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
                if (controle is not Button { Flyout: MenuFlyout menu } || c.Itens is null ||
                    menu.Items.Count != Math.Max(1, c.Itens.Count))
                    throw new InvalidOperationException($"Itens incorretos no menu {c.Id}.");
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

        foreach (var modulo in Faixas.Disponiveis)
        {
            var f = Faixas.Para(modulo);
            for (int i = 0; i < f.Abas.Count; i++)
            {
                faixa.Montar(f, i);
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
