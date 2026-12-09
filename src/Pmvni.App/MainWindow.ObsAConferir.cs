using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    /// <summary>O aviso amarelo do topo da janela do grupo (um só, reaproveitado entre os itens).</summary>
    InfoBar? avisoConferirNaJanela;

    void MostrarObsAConferirNaJanela(Projeto p, ItemRevisao it, bool editavel)
    {
        if (avisoConferirNaJanela is not null) R.PropCampos.Children.Remove(avisoConferirNaJanela);
        if (ObsAConferir.TextoNaJanela(p, it) is not { } motivo) return;
        if (avisoConferirNaJanela is null)
        {
            avisoConferirNaJanela = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, Title = "Conferir este item" };
            AutomationProperties.SetAutomationId(avisoConferirNaJanela, "AvisoObsAConferir");
            var botao = new Button { Content = "Marcar como conferido" };
            IconeDeAcao.SetGlifo(botao, Glifos.Marca);
            Dicas.Aplicar(botao, "Marcar como conferido",
                "Dispensa o aviso desta janela. Desfazer restaura o aviso.");
            botao.Click += async (_, _) =>
            {
                if (itemNasPropriedades is { } id) await TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(id, ObsAConferir.Campo, false)));
            };
            avisoConferirNaJanela.ActionButton = botao;
        }
        avisoConferirNaJanela.Message = motivo;
        avisoConferirNaJanela.ActionButton.IsEnabled = editavel;
        avisoConferirNaJanela.IsOpen = true;
        R.PropCampos.Children.Insert(0, avisoConferirNaJanela);
    }
}
