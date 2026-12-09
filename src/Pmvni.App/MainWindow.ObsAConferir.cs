using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    void MostrarObsAConferirNaJanela(Projeto p, ItemRevisao it, bool editavel)
    {
        if (ObsAConferir.TextoNaJanela(p, it) is not { } motivo) return;
        var aviso = R.PropAvisoConferir;
        if (aviso.ActionButton is null)
        {
            var botao = new Button { Content = "Marcar como conferido" };
            IconeDeAcao.SetGlifo(botao, Glifos.Marca);
            Dicas.Aplicar(botao, "Marcar como conferido", "Dispensa o aviso desta janela. Desfazer restaura o aviso.");
            botao.Click += async (_, _) =>
            {
                if (itemNasPropriedades is { } id) await TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(id, ObsAConferir.Campo, false)));
            };
            aviso.ActionButton = botao;
        }
        aviso.Message = motivo;
        aviso.ActionButton.IsEnabled = editavel;
        aviso.IsOpen = true;
    }
}
