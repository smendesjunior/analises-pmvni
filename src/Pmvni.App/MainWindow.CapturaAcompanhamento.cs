using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Acompanhamento;
using LinhaAc = Pmvni.Acompanhamento.LinhaProcesso;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O cenário --captura acompanhamento usa uma cópia da planilha fictícia e um perfil isolado.
    async Task ConferirReciclagemAcompanhamentoAsync(string pasta)
    {
        var altura = Ac.Lista.MaxHeight;
        var vistas = new Dictionary<Grid, (LinhaAc Processo, Button Editar, Button Mais, TextBlock Requerente)>();
        int reutilizadas = 0;
        int requerente = ColunasVisiveis.ToList().FindIndex(c => c.Chave == ChaveColuna.Requerente);
        try
        {
            // A amostra tem 19 processos. Uma janela de duas linhas força o ListView a reciclar o modelo.
            Ac.Lista.MaxHeight = 125;
            Raiz.UpdateLayout();
            foreach (var indice in new[] { 0, processosNaTela.Count - 1, processosNaTela.Count / 2, 0, processosNaTela.Count - 1, 0 })
            {
                Ac.Lista.ScrollIntoView(processosNaTela[indice]);
                await Task.Delay(180);
                Raiz.UpdateLayout();
                if (Ac.Lista.ContainerFromIndex(indice) is not ListViewItem visivel || !linhasMontadas.ContainsKey(visivel))
                    throw new InvalidOperationException($"O processo da posição {indice} não apareceu após a rolagem.");
                foreach (var (item, linha) in linhasMontadas)
                {
                    int posicao = Ac.Lista.IndexFromContainer(item);
                    if (posicao < 0 || !ReferenceEquals(linha.Grade.Tag, processosNaTela[posicao]))
                        throw new InvalidOperationException($"Na rolagem até {indice}, a posição {posicao} recebeu a linha {(linha.Grade.Tag as LinhaAc)?.Linha}.");
                    var atual = processosNaTela[posicao];
                    if (linha.Editar is not { } editar || !ReferenceEquals(editar.Tag, atual) || !ReferenceEquals(linha.Mais.Tag, atual) ||
                        AutomationProperties.GetName(item) != NomeAcessivelDaLinha(atual) ||
                        AutomationProperties.GetName(editar) != "Editar processo " + atual.Processo ||
                        AutomationProperties.GetName(linha.Mais) != "Mais ações do processo " + atual.Processo)
                        throw new InvalidOperationException($"Comando ou nome acessível incorreto para a linha {atual.Linha}. " +
                            $"Editar {(linha.Editar?.Tag as LinhaAc)?.Linha}, mais {(linha.Mais.Tag as LinhaAc)?.Linha}. " +
                            $"Nomes {AutomationProperties.GetName(item)}, {(linha.Editar is null ? "" : AutomationProperties.GetName(linha.Editar))}, {AutomationProperties.GetName(linha.Mais)}.");
                    var nome = linha.Celulas[requerente].Texto;
                    var esperado = atual.Texto(ChaveColuna.Requerente).ToUpper(CulturaPt);
                    if (nome.Text != (esperado.Length == 0 ? "—" : esperado) ||
                        linha.Fixas.Count != ColunasFixas || linha.Fixas.Any(f => !celulasFixas.Contains(f) ||
                            f.RenderTransform is not TranslateTransform t || Math.Abs(t.X - Ac.RolagemTabela.HorizontalOffset) > 1))
                        throw new InvalidOperationException("A linha reciclada perdeu o requerente ou o alinhamento das colunas fixas.");
                    if (vistas.TryGetValue(linha.Grade, out var antes) && !ReferenceEquals(antes.Processo, atual))
                    {
                        if (antes.Editar != editar || antes.Mais != linha.Mais || antes.Requerente != nome)
                            throw new InvalidOperationException("A grade repetida recriou os controles da linha.");
                        reutilizadas++;
                    }
                    vistas[linha.Grade] = (atual, editar, linha.Mais, nome);
                }
            }
        }
        finally
        {
            Ac.Lista.MaxHeight = altura;
            Raiz.UpdateLayout();
        }
        if (reutilizadas == 0) throw new InvalidOperationException("Nenhuma grade foi reaproveitada entre processos.");
        await File.AppendAllTextAsync(Path.Combine(pasta, "medicao-lista.txt"),
            $"{Environment.NewLine}{vistas.Count} grades distintas, {reutilizadas} trocas de processo com os mesmos controles.");
    }
}
